// Translated from behavioral/dynamodb/check_update_item_attribute_exists_on_zero_number_gates_the_increment.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-attribute-exists-on-zero-number-gates-the-increment</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemAttributeExistsOnZeroNumberGatesTheIncrement
{
    private const string Check = "update-item-attribute-exists-on-zero-number-gates-the-increment";

    /// <summary>
    /// attribute_exists is true for a Number attribute holding zero, so a guarded ADD applies; the
    /// same guard on an absent attribute or a missing item refuses and writes nothing.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-attribute-exists-on-zero-number-gates-the-increment")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-nexist-");
        await ddb.CreateKeyedTable(table, "acct", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 60);

        var counted = Item(("acct", S("counter-a")));
        await ddb.PutItemAsync(table, Item(("acct", S("counter-a")), ("hits", N("0"))));

        Task<UpdateItemResponse> Bump(Dictionary<string, AttributeValue> key, string attr) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "ADD #c :one",
            ConditionExpression = "attribute_exists(#c)",
            ExpressionAttributeNames = Names(("#c", attr)),
            ExpressionAttributeValues = Item((":one", N("1"))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        });

        async Task<(string? Code, string? Message)> CodeAndMessageOf(Func<Task<UpdateItemResponse>> call) =>
            (await Refusal(call, answer => $"expected a refusal, the call returned {answer}")).CodeAndMessage();

        var updated = (await Bump(counted, "hits")).Attributes;
        Ensure(Py.Equal(updated, Item(("hits", N("1")))), $"guarded ADD on a zero Number returned {Py.Repr(updated)}");

        var missingAttr = await CodeAndMessageOf(() => Bump(counted, "misses"));
        Ensure(Py.Equal(missingAttr, ConditionFailed), $"attribute_exists on an absent attribute answered {Py.Repr(missingAttr)}");
        var after = await ddb.ConsistentItem(table, counted);
        Ensure(
            Py.Equal(after, Item(("acct", S("counter-a")), ("hits", N("1")))),
            $"the counter item read back as {Py.Repr(after)}; expected hits=1 and no misses attribute");

        var ghost = Item(("acct", S("counter-never-written")));
        var missingItem = await CodeAndMessageOf(() => Bump(ghost, "hits"));
        Ensure(Py.Equal(missingItem, ConditionFailed), $"attribute_exists against a missing item answered {Py.Repr(missingItem)}");
        var absent = await ddb.ConsistentItem(table, ghost);
        Ensure(absent is null, $"a refused guarded ADD created an item: {Py.Repr(absent)}");
    }
}
