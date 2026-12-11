// Translated from behavioral/dynamodb/check_get_item_with_only_the_partition_key_of_a_composite_key_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemKeyChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.get-item-with-only-the-partition-key-of-a-composite-key-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetItemWithOnlyThePartitionKeyOfACompositeKeyRejected
{
    private const string Check = "get-item-with-only-the-partition-key-of-a-composite-key-rejected";

    /// <summary>
    /// GetItem on a partition-plus-sort-key table must name both key attributes: the partition
    /// key alone is refused even though a Query on that partition finds the stored item.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.get-item-with-only-the-partition-key-of-a-composite-key-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-getkey-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            AttributeDefinitions =
            [
                new AttributeDefinition("order_id", ScalarAttributeType.S),
                new AttributeDefinition("line", ScalarAttributeType.N),
            ],
            KeySchema = [new KeySchemaElement("order_id", KeyType.HASH), new KeySchemaElement("line", KeyType.RANGE)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 120));
        await ddb.AwaitTableAndIndexesActive(
            table, 240, status => $"table status was {Py.Repr(status == "NOT_VISIBLE" ? null : status)} after 240.0s, never ACTIVE", intervalSeconds: 2);

        var stored = Item(("order_id", S("ord-41")), ("line", N("3")), ("sku", S("lamp")));
        await ddb.PutItemAsync(table, stored);
        var fullKey = Item(("order_id", S("ord-41")), ("line", N("3")));
        var found = await ddb.ConsistentItem(table, fullKey);
        Ensure(Py.Equal(found, stored), $"GetItem with the full key returned {Py.Repr(found)}, expected {Py.Repr(stored)}");

        var partial = Item(("order_id", S("ord-41")));
        var got = (await Refusal(
            () => ddb.GetItemAsync(new GetItemRequest { TableName = table, Key = partial, ConsistentRead = true }),
            reply => $"the call should have been refused; it answered {reply}")).CodeAndMessage();
        Ensure(
            got == ("ValidationException", "The provided key element does not match the schema"),
            $"GetItem with only the partition key returned {Py.Repr(got)}");

        // The partition value itself is valid: a Query on it returns exactly the stored item.
        var q = await ddb.QueryAsync(new QueryRequest
        {
            TableName = table,
            KeyConditionExpression = "order_id = :o",
            ExpressionAttributeValues = Item((":o", S("ord-41"))),
            ConsistentRead = true,
        });
        Ensure(Py.Equal(q.Items, new[] { stored }), $"Query on the partition returned {Py.Repr(q.Items)}");
        var again = await ddb.ConsistentItem(table, fullKey);
        Ensure(Py.Equal(again, stored), $"the full-key GetItem after the refusal returned {Py.Repr(again)}");
    }
}
