// Translated from behavioral/dynamodb/check_delete_item_of_large_item_on_drained_table_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.delete-item-of-large-item-on-drained-table-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteItemOfLargeItemOnDrainedTableRejected
{
    private const string Check = "delete-item-of-large-item-on-drained-table-rejected";
    private const string Throttled = "ProvisionedThroughputExceededException";
    private const string ThrottledMessage =
        "The level of configured provisioned throughput for the table was exceeded. " +
        "Consider increasing your provisioning level with the UpdateTable API.";

    // Each payload item is about 370 KB, so one write or delete of it costs about 370 WCU.
    private static readonly string Payload = new('p', 370_000);

    // Upper bound on the drain: the burst stops at the first refused write.
    private const int MaxDrainWrites = 10;

    /// <summary>
    /// On a 1-WCU table whose write capacity a burst has used up, DeleteItem of a large item is
    /// refused with ProvisionedThroughputExceededException, its exact message and a table-write
    /// throttling reason, and the item stays readable; a delete before the burst succeeded.
    /// </summary>
    [Test]
    [KnownFidelityGap(FidelityGap.DynamoDbThroughput, "provisioned throughput is never enforced, so a burst of large writes never drains a 1-WCU table")]
    [DisplayName("dynamodb.delete-item-of-large-item-on-drained-table-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var setup = ctx.Dynamo;
        // No SDK retries: a retried throttle would hide the refusal under test.
        var ddb = ctx.DynamoClient(maxAttempts: 1);
        var table = FidelityContext.UniqueName("sim2real-ddb-drained-del-");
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
        var tableArn = (await setup.DescribeTableAsync(table)).Table.TableArn;

        // Positive control: before the burst, a delete of a small item is admitted and takes effect.
        await setup.PutItemAsync(table, Item(("pk", S("control")), ("n", N("1"))));
        var old = (await ddb.DeleteItemAsync(new DeleteItemRequest
        {
            TableName = table,
            Key = Item(("pk", S("control"))),
            ReturnValues = ReturnValue.ALL_OLD,
        })).Attributes;
        Ensure(Py.Equal(old, Item(("pk", S("control")), ("n", N("1")))), $"the admitted delete returned the old image {Py.Repr(old)}");
        var gone = await setup.ConsistentItem(table, Item(("pk", S("control"))));
        Ensure(gone is null, $"the admitted delete left the item behind: {Py.Repr(gone)}");

        var stored = new List<string>();
        var drainCodes = new List<string?>();
        for (var i = 0; i < MaxDrainWrites; i++)
        {
            var key = $"large-{i:00}";
            var error = await FidelityContext.CaptureError(() => ddb.PutItemAsync(table, Item(("pk", S(key)), ("payload", S(Payload)))));
            if (error is not null)
            {
                drainCodes.Add(error.Code);
                break;
            }

            stored.Add(key);
        }

        Ensure(
            drainCodes.SequenceEqual([Throttled]),
            $"writes of about 370 WCU each to a 1-WCU table: expected the burst to end on one " +
            $"{Throttled}, got refusals {Py.Repr(drainCodes)} after {stored.Count} admitted writes");
        Ensure(stored.Count > 0, "the first large write was refused, so there is no large item to delete");

        var victim = stored[0];
        var resp = await Refusal(
            () => ddb.DeleteItemAsync(table, Item(("pk", S(victim)))),
            result => $"expected the call to be refused, but it succeeded: {result}");
        Ensure(resp.Code == Throttled, $"expected {Throttled}, got {Py.Repr(resp.Code)}: {Py.Repr(resp.CodeAndMessage())}");
        Ensure(resp.Message == ThrottledMessage, $"expected the message {Py.Repr(ThrottledMessage)}, got {Py.Repr(resp.Message)}");
        var reasons = ((resp.Exception as ProvisionedThroughputExceededException)?.ThrottlingReasons ?? [])
            .Select(r => (r.Reason, r.Resource)).ToList();
        Ensure(
            reasons is { Count: 1 } && reasons[0] == ("TableWriteProvisionedThroughputExceeded", tableArn),
            $"the refused delete must name one table-write throttle on this table, got " +
            $"{reasons.Count} reasons {Py.Repr(reasons.Select(r => r.Reason))}, " +
            $"resource is this table: {Py.Repr(reasons.Select(r => r.Resource == tableArn))}");

        // Reads draw on read capacity, which the write burst did not touch.
        var still = await setup.GetItemAsync(new GetItemRequest
        {
            TableName = table,
            Key = Item(("pk", S(victim))),
            ConsistentRead = true,
            ProjectionExpression = "pk",
        });
        Ensure(
            Py.Equal(still.Item, Item(("pk", S(victim)))),
            $"the refused delete must leave the item in place; a consistent read returned {Py.Repr(still.Item)}");
    }
}
