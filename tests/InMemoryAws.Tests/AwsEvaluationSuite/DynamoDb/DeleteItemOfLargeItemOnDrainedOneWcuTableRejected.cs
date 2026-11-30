// Translated from behavioral/dynamodb/check_delete_item_of_large_item_on_drained_one_wcu_table_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.delete-item-of-large-item-on-drained-one-wcu-table-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteItemOfLargeItemOnDrainedOneWcuTableRejected
{
    private const string Check = "delete-item-of-large-item-on-drained-one-wcu-table-rejected";
    private static readonly string FillText = new('w', 380_000);
    private const int MaxPuts = 12;
    private const string Throttled =
        "The level of configured provisioned throughput for the table was exceeded. " +
        "Consider increasing your provisioning level with the UpdateTable API.";

    /// <summary>
    /// DeleteItem bills one unit per started KB of the item it removes, so once large writes drain a
    /// 1-WCU table a large delete is refused with ProvisionedThroughputExceededException naming the
    /// table and the item survives, while a small delete earlier succeeded.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/read-write-operations.html
    /// </summary>
    [Test]
    [KnownFidelityGap(FidelityGap.DynamoDbThroughput, "provisioned throughput is never enforced, so a 1-WCU table is never drained by large writes")]
    [DisplayName("dynamodb.delete-item-of-large-item-on-drained-one-wcu-table-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var once = ctx.DynamoClient(maxAttempts: 1);
        var ddb = ctx.Dynamo;

        // The billed size of a large delete, read on an on-demand table that never throttles.
        var meter = FidelityContext.UniqueName("sim2real-dimtr-");
        await ddb.CreateKeyedTable(meter, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, meter));
        await ddb.WaitForTableExists(meter, delaySeconds: 2, maxAttempts: 90);
        var cobble = Item(("pk", S("cobble")), ("fill", S(FillText)));
        // Item size is the UTF-8 length of every attribute name and string value.
        var size = cobble.Sum(kv => Encoding.UTF8.GetByteCount(kv.Key) + Encoding.UTF8.GetByteCount(kv.Value.S));
        var units = (double)((size + 1023) / 1024);
        var wrote = await ddb.PutItemAsync(new PutItemRequest { TableName = meter, Item = cobble, ReturnConsumedCapacity = ReturnConsumedCapacity.TOTAL });
        Ensure(
            wrote.ConsumedCapacity?.CapacityUnits == units,
            $"writing a {size}-byte item was billed {Py.Repr(wrote.ConsumedCapacity?.CapacityUnits)}, expected {units}");
        var removed = await ddb.DeleteItemAsync(new DeleteItemRequest
        {
            TableName = meter,
            Key = Item(("pk", S("cobble"))),
            ReturnConsumedCapacity = ReturnConsumedCapacity.TOTAL,
        });
        Ensure(
            removed.ConsumedCapacity?.CapacityUnits == units,
            $"deleting a {size}-byte item was billed {Py.Repr(removed.ConsumedCapacity?.CapacityUnits)}, expected the item's size of {units} units");
        Ensure(await ddb.ConsistentItem(meter, Item(("pk", S("cobble")))) is null, "the large item is still readable after its delete succeeded");

        var table = FidelityContext.UniqueName("sim2real-diwcu-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            KeySchema = [new KeySchemaElement("pk", KeyType.HASH)],
            AttributeDefinitions = [new AttributeDefinition("pk", ScalarAttributeType.S)],
            BillingMode = BillingMode.PROVISIONED,
            ProvisionedThroughput = new ProvisionedThroughput { ReadCapacityUnits = 1, WriteCapacityUnits = 1 },
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);
        var tableArn = (await ddb.DescribeTableAsync(table)).Table.TableArn;

        // Legal neighbour: removing a small item costs one unit and succeeds.
        await ddb.PutItemAsync(table, Item(("pk", S("pebble"))));
        var gone = await once.DeleteItemAsync(new DeleteItemRequest
        {
            TableName = table,
            Key = Item(("pk", S("pebble"))),
            ReturnConsumedCapacity = ReturnConsumedCapacity.TOTAL,
        });
        Ensure(gone.ConsumedCapacity?.CapacityUnits == 1.0, $"deleting a small item was billed {Py.Repr(gone.ConsumedCapacity?.CapacityUnits)}, expected 1.0 unit");
        Ensure(await ddb.ConsistentItem(table, Item(("pk", S("pebble")))) is null, "the small item is still readable after its delete succeeded");

        await ddb.PutItemAsync(table, Item(("pk", S("boulder")), ("fill", S(FillText))));

        // Large writes until the table refuses one, so its capacity is spent.
        string? drained = null;
        for (var i = 0; i < MaxPuts; i++)
        {
            var error = await FidelityContext.CaptureError(() => once.PutItemAsync(table, Item(("pk", S($"rock-{i:00}")), ("fill", S(FillText)))));
            if (error is not null)
            {
                drained = error.Code;
                break;
            }
        }

        Ensure(
            drained == "ProvisionedThroughputExceededException",
            $"{MaxPuts} writes of ~372 KB to a 1-WCU table ended with {Py.Repr(drained)}, expected a " +
            "ProvisionedThroughputExceededException");

        var refusal = await Refusal(
            () => once.DeleteItemAsync(table, Item(("pk", S("boulder")))),
            result => $"deleting a ~372 KB item from a drained 1-WCU table succeeded: {result}");
        Ensure(refusal.Code == "ProvisionedThroughputExceededException", $"the over-capacity delete was refused with {Py.Repr(refusal.Code)}");
        Ensure(refusal.Message == Throttled, $"the refusal message was {Py.Repr(refusal.Message)}");
        var reasons = ((refusal.Exception as ProvisionedThroughputExceededException)?.ThrottlingReasons ?? [])
            .Select(r => (r.Reason, r.Resource)).ToList();
        Ensure(
            reasons is { Count: 1 } && reasons[0] == ("TableWriteProvisionedThroughputExceeded", tableArn),
            $"ThrottlingReasons were {Py.Repr(reasons.Select(r => r.Reason))} naming " +
            $"{reasons.Count(r => r.Resource == tableArn)} of {reasons.Count} entries as this table; " +
            "expected one TableWriteProvisionedThroughputExceeded entry for the table");

        var kept = await ddb.GetItemAsync(new GetItemRequest
        {
            TableName = table,
            Key = Item(("pk", S("boulder"))),
            ConsistentRead = true,
            ProjectionExpression = "pk",
        });
        Ensure(
            Py.Equal(kept.Item, Item(("pk", S("boulder")))),
            $"the large item read back as {Py.Repr(Sorted(kept.Item?.Keys))} after its delete was " +
            "refused; a throttled DeleteItem must leave the item in place");
    }
}
