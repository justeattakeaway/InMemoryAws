// Translated from behavioral/dynamodb/check_update_item_missing_sort_key_with_partition_key_set_precedence_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-missing-sort-key-with-partition-key-set-precedence-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemMissingSortKeyWithPartitionKeySetPrecedenceRejected
{
    private const string Check = "update-item-missing-sort-key-with-partition-key-set-precedence-rejected";

    private static readonly (string, string) KeyMismatch = ("ValidationException", "The provided key element does not match the schema");

    private static readonly (string, string) KeyImmutable = (
        "ValidationException",
        "One or more parameter values were invalid: Cannot update attribute pk. " +
        "This attribute is part of the key");

    /// <summary>
    /// An UpdateItem whose Key omits the sort key and whose SET targets the partition key is
    /// refused for the key mismatch; the losing key-attribute-update refusal is not reported.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-missing-sort-key-with-partition-key-set-precedence-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-updprec-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            KeySchema = [new KeySchemaElement("pk", KeyType.HASH), new KeySchemaElement("sk", KeyType.RANGE)],
            AttributeDefinitions = [new AttributeDefinition("pk", ScalarAttributeType.S), new AttributeDefinition("sk", ScalarAttributeType.S)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 150));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 150);

        var fullKey = Item(("pk", S("order-7")), ("sk", S("line-1")));
        var partialKey = Item(("pk", S("order-7")));
        await ddb.PutItemAsync(table, Item(("pk", S("order-7")), ("sk", S("line-1")), ("qty", N("1"))));

        Task<UpdateItemResponse> Update(Dictionary<string, AttributeValue> key, (string Expression, Dictionary<string, AttributeValue> Values) set) =>
            ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = set.Expression,
                ExpressionAttributeValues = set.Values,
            });

        async Task<(string?, string?)> Refused(Func<Task<UpdateItemResponse>> fn) => (await Refusal(
            fn, result => $"the UpdateItem was expected to be refused but succeeded: {result}")).CodeAndMessage();

        var setQty = ("SET qty = :q", Item((":q", N("2"))));
        var setPk = ("SET pk = :p", Item((":p", S("order-8"))));
        var aloneKey = await Refused(() => Update(partialKey, setQty));
        Ensure(aloneKey == KeyMismatch, $"partial key alone was refused with {Py.Repr(aloneKey)}");
        var aloneSet = await Refused(() => Update(fullKey, setPk));
        Ensure(aloneSet == KeyImmutable, $"SET on the partition key alone was refused with {Py.Repr(aloneSet)}");
        var both = await Refused(() => Update(partialKey, setPk));
        Ensure(
            both == KeyMismatch,
            $"with both defects UpdateItem answered {Py.Repr(both)}, expected the key mismatch {Py.Repr(KeyMismatch)}");

        var stored = await ddb.ConsistentItem(table, fullKey);
        Ensure(
            Py.Equal(stored, Item(("pk", S("order-7")), ("sk", S("line-1")), ("qty", N("1")))),
            $"the refused updates changed the item: {Py.Repr(stored)}");
        var moved = await ddb.ConsistentItem(table, Item(("pk", S("order-8")), ("sk", S("line-1"))));
        Ensure(moved is null, $"a refused partition-key SET created an item: {Py.Repr(moved)}");

        await Update(fullKey, setQty);
        var after = await ddb.ConsistentItem(table, fullKey);
        Ensure(
            Py.Equal(after, Item(("pk", S("order-7")), ("sk", S("line-1")), ("qty", N("2")))),
            $"with the full key and a non-key SET the update should apply; the item reads {Py.Repr(after)}");
    }
}
