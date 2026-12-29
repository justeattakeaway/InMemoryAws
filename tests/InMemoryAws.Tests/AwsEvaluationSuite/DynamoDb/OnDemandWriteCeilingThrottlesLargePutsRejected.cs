// Translated from behavioral/dynamodb/check_on_demand_write_ceiling_throttles_large_puts_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Globalization;
using System.Text.RegularExpressions;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbBoundedWaits;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.on-demand-write-ceiling-throttles-large-puts-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class OnDemandWriteCeilingThrottlesLargePutsRejected
{
    private const string Check = "on-demand-write-ceiling-throttles-large-puts-rejected";

    // About 372 KB per item, so each put costs several hundred write request units against a
    // ceiling of one unit per second; a dozen such puts outrun any retained burst.
    private static readonly string Payload = new('w', 380_000);
    private const int PutAttempts = 12;
    private const string CeilingMessage = "Throughput exceeds the maximum OnDemandThroughput configured on table or index";

    /// <summary>
    /// An on-demand table capped at one write request unit throttles large puts with
    /// ThrottlingException and a TableWriteMaxOnDemandThroughputExceeded reason naming the table; the
    /// refused put stores nothing, and once the ceiling is removed the identical put is stored.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/on-demand-capacity-mode-max-throughput.html
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/throttling-ondemand-capacity-exceeded-mitigation.html
    /// </summary>
    [Test]
    [KnownFidelityGap(FidelityGap.DynamoDbThroughput, "an on-demand table's MaxWriteRequestUnits is never enforced, so every write over it is accepted")]
    [DisplayName("dynamodb.on-demand-write-ceiling-throttles-large-puts-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        // A throttle has to reach the check instead of being absorbed by SDK retries.
        var single = ctx.DynamoClient(maxAttempts: 1);
        var ddb = ctx.Dynamo;

        var table = FidelityContext.UniqueName("sim2real-odwcap-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            KeySchema = [new KeySchemaElement("pk", KeyType.HASH)],
            AttributeDefinitions = [new AttributeDefinition("pk", ScalarAttributeType.S)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            OnDemandThroughput = new OnDemandThroughput { MaxWriteRequestUnits = 1 },
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DropTable(ddb, table));
        var desc = await WaitActive(ctx, ddb, table);
        var tableArn = desc.TableArn;
        Ensure(
            Regex.IsMatch(tableArn, $"^arn:aws[a-z-]*:dynamodb:{Regex.Escape(ctx.Region)}:{ctx.Account}:table/{Regex.Escape(table)}\\z"),
            $"the table ARN has an unexpected form: {Py.Repr(tableArn)}");
        var ceiling = desc.OnDemandThroughput?.MaxWriteRequestUnits;
        Ensure(ceiling == 1, $"the table reports a write ceiling of {Py.Repr(ceiling)}, expected 1");

        // Legal neighbour: a tiny put costs one unit and is accepted under the same ceiling.
        var tiny = await single.PutItemAsync(new PutItemRequest
        {
            TableName = table, Item = Item(("pk", S("tiny"))), ReturnConsumedCapacity = ReturnConsumedCapacity.TOTAL,
        });
        Ensure(
            tiny.ConsumedCapacity.CapacityUnits == 1.0,
            $"a tiny put was billed {Py.Repr(DynamoDbItemKeyChecks.Shown(tiny.ConsumedCapacity))}, expected 1.0 unit");

        var stored = new List<string>();
        string? refusedKey = null;
        AwsError? refusal = null;
        for (var n = 0; n < PutAttempts; n++)
        {
            var key = "bulk-" + n.ToString("00", CultureInfo.InvariantCulture);
            refusal = await FidelityContext.CaptureError(() => single.PutItemAsync(table, Item(("pk", S(key)), ("body", S(Payload)))));
            if (refusal is not null)
            {
                refusedKey = key;
                break;
            }

            stored.Add(key);
        }

        Ensure(
            refusal is not null && refusedKey is not null,
            $"all {PutAttempts} puts of a ~372 KB item were accepted under a one-unit write ceiling");
        Ensure(
            refusal.CodeAndMessage() == ("ThrottlingException", CeilingMessage),
            $"the over-ceiling put was refused with {Py.Repr(refusal.CodeAndMessage())}");
        var reasons = ((refusal.Exception as ThrottlingException)?.ThrottlingReasons ?? []).Select(r => (r.Reason, r.Resource)).ToList();
        Ensure(
            reasons.SequenceEqual([("TableWriteMaxOnDemandThroughputExceeded", tableArn)]),
            $"ThrottlingReasons were {Py.Repr(reasons.Select(r => r.Reason).ToList())} with " +
            $"{reasons.Count(r => r.Resource == tableArn)} of {reasons.Count} naming this table");

        Ensure(!await Present(ddb, table, refusedKey), $"the throttled put of {Py.Repr(refusedKey)} was stored");
        var missing = new List<string>();
        foreach (var k in stored)
        {
            if (!await Present(ddb, table, k))
            {
                missing.Add(k);
            }
        }

        Ensure(missing.Count == 0, $"accepted puts {Py.Repr(missing)} are not readable");

        await ddb.UpdateTableAsync(new UpdateTableRequest { TableName = table, OnDemandThroughput = new OnDemandThroughput { MaxWriteRequestUnits = -1 } });
        var lifted = (await WaitActive(ctx, ddb, table)).OnDemandThroughput?.MaxWriteRequestUnits;
        Ensure(lifted == -1, $"after removing the ceiling the table reports {Py.Repr(lifted)}, expected -1");

        // The removed ceiling may take a moment to reach the write path; retry only its throttle.
        var landed = false;
        var delay = 2.0;
        for (var i = 0; i < 8; i++)
        {
            try
            {
                await single.PutItemAsync(table, Item(("pk", S(refusedKey)), ("body", S(Payload))));
                landed = true;
                break;
            }
            catch (AmazonDynamoDBException ex) when (ex.ErrorCode == "ThrottlingException")
            {
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(delay));
            delay = Math.Min(delay * 2, 16.0);
        }

        Ensure(landed, "the identical put was still throttled after the write ceiling was removed");
        var body = await ddb.ConsistentItem(table, Item(("pk", S(refusedKey))));
        Ensure(
            Py.Equal(body?.GetValueOrDefault("body"), S(Payload)),
            $"the re-sent put of {Py.Repr(refusedKey)} did not store its full body");
    }

    private static async Task<TableDescription> WaitActive(FidelityContext ctx, IAmazonDynamoDB ddb, string table)
    {
        var cap = Cap(ctx, 240.0, 60.0, 5.0);
        return await Until(
            async () => (await ddb.DescribeTableAsync(table)).Table,
            t => t.TableStatus?.Value == "ACTIVE",
            cap,
            t => $"table stayed {Py.Repr(t.TableStatus)} for {cap:0}s");
    }

    private static async Task<bool> Present(IAmazonDynamoDB ddb, string table, string key) =>
        (await ddb.GetItemAsync(new GetItemRequest
        {
            TableName = table, Key = Item(("pk", S(key))), ConsistentRead = true, ProjectionExpression = "pk",
        })).Item is not null;
}
