// Translated from behavioral/dynamodb/check_conditional_put_of_numerically_equal_key_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.conditional-put-of-numerically-equal-key-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ConditionalPutOfNumericallyEqualKeyRejected
{
    private const string Check = "conditional-put-of-numerically-equal-key-rejected";

    /// <summary>
    /// A create-only PutItem (attribute_not_exists on the key) is refused when the item exists
    /// under another spelling of the same Number key, and the stored item is left as it was.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.conditional-put-of-numerically-equal-key-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-numcond-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            AttributeDefinitions = [new AttributeDefinition("order", ScalarAttributeType.N)],
            KeySchema = [new KeySchemaElement("order", KeyType.HASH)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 120);

        Task<PutItemResponse> CreateOnly(string number, string owner) => ddb.PutItemAsync(new PutItemRequest
        {
            TableName = table,
            Item = Item(("order", N(number)), ("owner", S(owner))),
            ConditionExpression = "attribute_not_exists(#k)",
            ExpressionAttributeNames = Names(("#k", "order")),
            ReturnValuesOnConditionCheckFailure = ReturnValuesOnConditionCheckFailure.ALL_OLD,
        });

        // Positive control: the create-only put succeeds on a key that is not there yet.
        await CreateOnly("700", "first-writer");
        var seeded = await ddb.ConsistentItem(table, Item(("order", N("700"))));
        Ensure(
            Py.Equal(seeded, Item(("order", N("700")), ("owner", S("first-writer")))),
            $"the create-only put of order 700 read back as {Py.Repr(seeded)}");

        var resp = await Refusal(
            () => CreateOnly("7.00E2", "second-writer"),
            result => $"the call was expected to be refused but returned {result}");
        var got = resp.CodeAndMessage();
        Ensure(
            got == ("ConditionalCheckFailedException", "The conditional request failed"),
            $"a create-only put of '7.00E2' over the stored 700 answered {Py.Repr(got)}");
        Ensure(
            Py.Equal(resp.OldItem(), Item(("order", N("700")), ("owner", S("first-writer")))),
            $"the refusal reported the existing item as {Py.Repr(resp.OldItem())}; expected order 700 " +
            "owned by first-writer");

        var after = await ddb.ConsistentItem(table, Item(("order", N("7E2"))));
        Ensure(
            Py.Equal(after, Item(("order", N("700")), ("owner", S("first-writer")))),
            $"after the refused put the item reads {Py.Repr(after)}; it must be unchanged");

        // Legal neighbour: a numerically different key passes the same condition.
        await CreateOnly("700.5", "second-writer");
        var other = await ddb.ConsistentItem(table, Item(("order", N("700.50"))));
        Ensure(
            Py.Equal(other, Item(("order", N("700.5")), ("owner", S("second-writer")))),
            $"the create-only put of order 700.5 read back as {Py.Repr(other)}");
    }
}
