// Translated from behavioral/dynamodb/check_transact_write_on_drained_one_wcu_table_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.transact-write-on-drained-one-wcu-table-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class TransactWriteOnDrainedOneWcuTableRejected
{
    private const string Check = "transact-write-on-drained-one-wcu-table-rejected";
    private const string Throttled = "ProvisionedThroughputExceededException";
    private const string ThrottledMessage =
        "The level of configured provisioned throughput for the table was exceeded. " +
        "Consider increasing your provisioning level with the UpdateTable API.";

    // About 360 KB per filler item: each admitted write spends about 360 WCU.
    private static readonly string Filler = new('f', 360_000);

    // Upper bound on the drain: the burst stops at the first refused write.
    private const int MaxDrainWrites = 10;

    /// <summary>
    /// On a 1-WCU table whose write capacity a burst has used up, TransactWriteItems is refused
    /// with ProvisionedThroughputExceededException and its exact message and writes neither of its
    /// items; the same transaction shape before the burst committed both.
    /// </summary>
    [Test]
    [KnownFidelityGap(FidelityGap.DynamoDbThroughput, "provisioned throughput is never enforced, so a 1-WCU table is never drained by large writes")]
    [DisplayName("dynamodb.transact-write-on-drained-one-wcu-table-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var setup = ctx.Dynamo;
        // No SDK retries: a retried throttle would hide the refusal under test.
        var ddb = ctx.DynamoClient(maxAttempts: 1);
        var table = FidelityContext.UniqueName("sim2real-ddb-drained-tx-");
        await setup.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            KeySchema = [new KeySchemaElement("pk", KeyType.HASH)],
            AttributeDefinitions = [new AttributeDefinition("pk", ScalarAttributeType.S)],
            BillingMode = BillingMode.PROVISIONED,
            ProvisionedThroughput = new ProvisionedThroughput { ReadCapacityUnits = 1, WriteCapacityUnits = 1 },
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DropTable(setup, table, waitMaxAttempts: 90));
        await setup.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        // Positive control: before the burst the two-item transaction commits both items.
        await ddb.TransactWriteItemsAsync(new TransactWriteItemsRequest { TransactItems = Order(table, "early", 3) });
        var early = await Present(setup, table, "early");
        Ensure(
            early.SequenceEqual(["order#early", "line#early"]),
            $"the admitted transaction must write both items, found {Py.Repr(early)}");

        var admitted = 0;
        var drainCodes = new List<string?>();
        for (var i = 0; i < MaxDrainWrites; i++)
        {
            var error = await FidelityContext.CaptureError(
                () => ddb.PutItemAsync(table, Item(("pk", S($"filler-{i:00}")), ("blob", S(Filler)))));
            if (error is not null)
            {
                drainCodes.Add(error.Code);
                break;
            }

            admitted++;
        }

        Ensure(
            drainCodes.SequenceEqual([Throttled]),
            $"writes of about 360 WCU each to a 1-WCU table: expected the burst to end on one " +
            $"{Throttled}, got refusals {Py.Repr(drainCodes)} after {Py.Repr(admitted)} admitted writes");

        var err = await Refusal(
            () => ddb.TransactWriteItemsAsync(new TransactWriteItemsRequest { TransactItems = Order(table, "late", 5) }),
            result => $"expected the call to be refused, but it succeeded: {result}");
        var errDict = new Dictionary<string, object?> { ["Code"] = err.Code, ["Message"] = err.Message };
        Ensure(err.Code == Throttled, $"expected {Throttled}, got {Py.Repr(err.Code)}: {Py.Repr(errDict)}");
        Ensure(err.Message == ThrottledMessage, $"expected the message {Py.Repr(ThrottledMessage)}, got {Py.Repr(err.Message)}");

        // Reads draw on read capacity, which the write burst did not touch.
        var late = await Present(setup, table, "late");
        Ensure(late.Count == 0, $"a refused transaction must write nothing, found {Py.Repr(late)}");
        early = await Present(setup, table, "early");
        Ensure(
            early.SequenceEqual(["order#early", "line#early"]),
            $"the refusal must not disturb the committed transaction, found {Py.Repr(early)}");
    }

    /// <summary>The check's <c>_order</c>: a two-item transaction, an order row and its line row, written together or not at all.</summary>
    private static List<TransactWriteItem> Order(string table, string orderId, int qty) =>
    [
        new TransactWriteItem
        {
            Put = new Put
            {
                TableName = table,
                Item = Item(("pk", S($"order#{orderId}")), ("qty", N($"{qty}"))),
                ConditionExpression = "attribute_not_exists(pk)",
            },
        },
        new TransactWriteItem { Put = new Put { TableName = table, Item = Item(("pk", S($"line#{orderId}")), ("qty", N($"{qty}"))) } },
    ];

    private static async Task<List<string>> Present(IAmazonDynamoDB ddb, string table, string orderId)
    {
        var found = new List<string>();
        foreach (var k in new[] { $"order#{orderId}", $"line#{orderId}" })
        {
            if (await ddb.ConsistentItem(table, Item(("pk", S(k)))) is not null)
            {
                found.Add(k);
            }
        }

        return found;
    }
}
