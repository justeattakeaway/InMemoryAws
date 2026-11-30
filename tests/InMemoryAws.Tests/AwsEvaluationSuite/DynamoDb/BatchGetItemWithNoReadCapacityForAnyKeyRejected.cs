// Translated from behavioral/dynamodb/check_batch_get_item_with_no_read_capacity_for_any_key_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.batch-get-item-with-no-read-capacity-for-any-key-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class BatchGetItemWithNoReadCapacityForAnyKeyRejected
{
    private const string Check = "batch-get-item-with-no-read-capacity-for-any-key-rejected";

    // Three ~120 KB items: one strongly consistent batch read of all three costs about 90 read units.
    private static readonly string Fill = new('g', 120 * 1024);
    private static readonly string[] Keys = ["alpha", "bravo", "charlie"];
    private const int Ceiling = 25;

    // A key-only item whose strongly consistent read costs one unit, within the provisioned rate.
    private const string Small = "tiny";
    private const string Text =
        "The level of configured provisioned throughput for the table was exceeded. " +
        "Consider increasing your provisioning level with the UpdateTable API.";

    /// <summary>
    /// When a 1-RCU table has read capacity for none of a batch's keys, BatchGetItem raises
    /// ProvisionedThroughputExceededException with a table read reason instead of a 200.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/APIReference/API_BatchGetItem.html
    /// </summary>
    [Test]
    [KnownFidelityGap(FidelityGap.DynamoDbThroughput, "provisioned throughput is never enforced, so a 1-RCU table serves every ~90-unit batch read")]
    [DisplayName("dynamodb.batch-get-item-with-no-read-capacity-for-any-key-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        // A single attempt per call keeps the SDK from retrying the refusal.
        var bare = ctx.DynamoClient(maxAttempts: 1);
        var ddb = ctx.Dynamo;

        var tight = await NewTable(ctx, ddb, "onercu", 1);
        var open = await NewTable(ctx, ddb, "ondemand", null);
        var tightArn = (await ddb.DescribeTableAsync(tight)).Table.TableArn;

        // Before any heavy read, a one-unit batch read is served by the 1-RCU table.
        var probe = await bare.BatchGetItemAsync(new BatchGetItemRequest
        {
            RequestItems = new() { [tight] = new KeysAndAttributes { Keys = [Item(("k", S(Small)))], ConsistentRead = true } },
        });
        var seen = probe.Responses[tight].Select(i => i["k"].S).ToList();
        Ensure(
            seen.SequenceEqual([Small]) && probe.UnprocessedKeys is not { Count: > 0 },
            $"a one-unit batch read of the 1-RCU table returned {Py.Repr(seen)} with unprocessed " +
            $"{Py.Repr(probe.UnprocessedKeys)}");

        var answered = 0;
        AwsError? failure = null;
        for (var i = 0; i < Ceiling; i++)
        {
            var (output, error) = await FidelityContext.Capture(() => bare.BatchGetItemAsync(new BatchGetItemRequest { RequestItems = Request(tight) }));
            if (error is not null)
            {
                failure = error;
                break;
            }

            var pending = output!.UnprocessedKeys?.GetValueOrDefault(tight)?.Keys ?? [];
            var returned = output.Responses[tight];
            Ensure(
                pending.Count < Keys.Length,
                $"a 200 left all {Keys.Length} keys unprocessed; with no key readable the call must raise instead");
            Ensure(
                returned.Count + pending.Count == Keys.Length,
                $"{returned.Count} items returned plus {pending.Count} unprocessed keys do not " +
                $"account for the {Keys.Length} requested");
            answered++;
        }

        Ensure(
            failure is not null,
            $"{Ceiling} strongly consistent ~90-unit batch reads were all at least partly served " +
            "by a table provisioned at 1 RCU; read capacity was never enforced");
        Ensure(
            failure.CodeAndMessage() == ("ProvisionedThroughputExceededException", Text),
            $"after {answered} answered batches the refusal was {Py.Repr(failure.CodeAndMessage())}");
        var cause = (failure.Exception as ProvisionedThroughputExceededException)?.ThrottlingReasons?
            .Select(r => (r.Reason, r.Resource)).ToList();
        Ensure(
            cause is { Count: 1 } && cause[0] == ("TableReadProvisionedThroughputExceeded", tightArn),
            $"ThrottlingReasons was {Py.Repr(cause)}; expected one table-read reason naming the table");

        // The identical batch against an on-demand table returns every item.
        var full = await bare.BatchGetItemAsync(new BatchGetItemRequest { RequestItems = Request(open) });
        var names = Sorted(full.Responses[open].Select(i => i["k"].S));
        Ensure(
            names.SequenceEqual(Keys) && full.UnprocessedKeys is not { Count: > 0 },
            $"the on-demand table returned {Py.Repr(names)} with unprocessed {Py.Repr(full.UnprocessedKeys)}");
    }

    private static async Task<string> NewTable(FidelityContext ctx, IAmazonDynamoDB ddb, string kind, int? units)
    {
        var table = FidelityContext.UniqueName($"sim2real-bgcap-{kind}-");
        var request = new CreateTableRequest
        {
            TableName = table,
            AttributeDefinitions = [new AttributeDefinition("k", ScalarAttributeType.S)],
            KeySchema = [new KeySchemaElement("k", KeyType.HASH)],
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        };
        if (units is { } u)
        {
            request.ProvisionedThroughput = new ProvisionedThroughput { ReadCapacityUnits = u, WriteCapacityUnits = u };
        }
        else
        {
            request.BillingMode = BillingMode.PAY_PER_REQUEST;
        }

        await ddb.CreateTableAsync(request);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);
        await ddb.PutItemAsync(table, Item(("k", S(Small))));
        foreach (var k in Keys)
        {
            await ddb.PutItemAsync(table, Item(("k", S(k)), ("fill", S(Fill))));
        }

        return table;
    }

    private static Dictionary<string, KeysAndAttributes> Request(string table) => new(StringComparer.Ordinal)
    {
        [table] = new KeysAndAttributes { Keys = [.. Keys.Select(k => Item(("k", S(k))))], ConsistentRead = true },
    };
}
