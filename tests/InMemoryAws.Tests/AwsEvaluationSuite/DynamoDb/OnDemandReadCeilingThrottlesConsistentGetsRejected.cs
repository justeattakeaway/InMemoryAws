// Translated from behavioral/dynamodb/check_on_demand_read_ceiling_throttles_consistent_gets_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.RegularExpressions;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbBoundedWaits;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.on-demand-read-ceiling-throttles-consistent-gets-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class OnDemandReadCeilingThrottlesConsistentGetsRejected
{
    private const string Check = "on-demand-read-ceiling-throttles-consistent-gets-rejected";

    // About 372 KB, so one strongly consistent read of it costs 93 read request units; twenty such
    // reads far exceed a one-unit read ceiling plus any burst it retains.
    private static readonly string Payload = new('r', 380_000);
    private const int ReadAttempts = 20;
    private const string CeilingMessage = "Throughput exceeds the maximum OnDemandThroughput configured on table or index";

    /// <summary>
    /// An on-demand table with a one-unit read ceiling throttles repeated consistent reads of a large
    /// item with ThrottlingException and a TableReadMaxOnDemandThroughputExceeded reason for the table;
    /// lifting the ceiling serves the same read in full.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/on-demand-capacity-mode-max-throughput.html
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/throttling-ondemand-capacity-exceeded-mitigation.html
    /// </summary>
    [Test]
    [KnownFidelityGap(FidelityGap.DynamoDbThroughput, "an on-demand table's MaxReadRequestUnits is never enforced, so every read over it is served")]
    [DisplayName("dynamodb.on-demand-read-ceiling-throttles-consistent-gets-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        // A throttle has to reach the check instead of being absorbed by SDK retries.
        var single = ctx.DynamoClient(maxAttempts: 1);
        var ddb = ctx.Dynamo;

        var table = FidelityContext.UniqueName("sim2real-odrcap-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            KeySchema = [new KeySchemaElement("pk", KeyType.HASH)],
            AttributeDefinitions = [new AttributeDefinition("pk", ScalarAttributeType.S)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            OnDemandThroughput = new OnDemandThroughput { MaxReadRequestUnits = 1 },
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DropTable(ddb, table));
        var info = await WaitActive(ctx, ddb, table);
        var tableArn = info.TableArn;
        Ensure(
            Regex.IsMatch(tableArn, $"^arn:aws[a-z-]*:dynamodb:{Regex.Escape(ctx.Region)}:{ctx.Account}:table/{Regex.Escape(table)}\\z"),
            $"the table ARN has an unexpected form: {Py.Repr(tableArn)}");
        var readCap = info.OnDemandThroughput?.MaxReadRequestUnits;
        Ensure(readCap == 1, $"the table reports a read ceiling of {Py.Repr(readCap)}, expected 1");

        // The item every read below asks for.
        await single.PutItemAsync(table, Item(("pk", S("big")), ("body", S(Payload))));

        var served = 0;
        AwsError? refusal = null;
        for (var i = 0; i < ReadAttempts; i++)
        {
            var (got, error) = await FidelityContext.Capture(() => ReadBig(single, table));
            if (error is not null)
            {
                refusal = error;
                break;
            }

            served++;
            Ensure(Py.Equal(got!.Item["body"], S(Payload)), $"read {served} returned a different body");
            Ensure(
                got.ConsumedCapacity.CapacityUnits == 93.0,
                $"a consistent read of the large item was billed {Py.Repr(DynamoDbItemKeyChecks.Shown(got.ConsumedCapacity))}, " +
                "expected 93.0 units");
        }

        Ensure(
            refusal is not null,
            $"all {ReadAttempts} consistent reads of a ~372 KB item were served under a one-unit " +
            "read ceiling");
        Ensure(
            refusal.CodeAndMessage() == ("ThrottlingException", CeilingMessage),
            $"the over-ceiling read was refused with {Py.Repr(refusal.CodeAndMessage())}");
        var reasons = ((refusal.Exception as ThrottlingException)?.ThrottlingReasons ?? []).Select(r => (r.Reason, r.Resource)).ToList();
        Ensure(
            reasons.SequenceEqual([("TableReadMaxOnDemandThroughputExceeded", tableArn)]),
            $"throttlingReasons were {Py.Repr(reasons.Select(r => r.Reason).ToList())} with " +
            $"{reasons.Count(r => r.Resource == tableArn)} of {reasons.Count} naming this table");

        await ddb.UpdateTableAsync(new UpdateTableRequest { TableName = table, OnDemandThroughput = new OnDemandThroughput { MaxReadRequestUnits = -1 } });
        var lifted = (await WaitActive(ctx, ddb, table)).OnDemandThroughput?.MaxReadRequestUnits;
        Ensure(lifted == -1, $"after removing the ceiling the table reports {Py.Repr(lifted)}, expected -1");

        // The removed ceiling may take a moment to reach the read path; retry only its throttle.
        GetItemResponse? again = null;
        var pause = 2.0;
        for (var i = 0; i < 8; i++)
        {
            try
            {
                again = await ReadBig(single, table);
                break;
            }
            catch (AmazonDynamoDBException ex) when (ex.ErrorCode == "ThrottlingException")
            {
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 2, 16.0);
        }

        Ensure(again is not null, "the read was still throttled after the read ceiling was removed");
        Ensure(Py.Equal(again.Item["body"], S(Payload)), "the read after lifting returned another body");
    }

    private static async Task<TableDescription> WaitActive(FidelityContext ctx, IAmazonDynamoDB ddb, string table)
    {
        var cap = Cap(ctx, 240.0, 60.0, 5.0);
        return await Until(
            async () => (await ddb.DescribeTableAsync(table)).Table,
            t => t.TableStatus?.Value == "ACTIVE",
            cap,
            t => $"table remained {Py.Repr(t.TableStatus)} past {cap:0}s");
    }

    private static Task<GetItemResponse> ReadBig(IAmazonDynamoDB client, string table) => client.GetItemAsync(new GetItemRequest
    {
        TableName = table, Key = Item(("pk", S("big"))), ConsistentRead = true, ReturnConsumedCapacity = ReturnConsumedCapacity.TOTAL,
    });
}
