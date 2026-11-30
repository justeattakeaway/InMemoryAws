// Translated from behavioral/dynamodb/check_update_item_attribute_not_exists_on_null_typed_attribute_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-attribute-not-exists-on-null-typed-attribute-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemAttributeNotExistsOnNullTypedAttributeRejected
{
    private const string Check = "update-item-attribute-not-exists-on-null-typed-attribute-rejected";

    /// <summary>
    /// An attribute stored as NULL exists, so attribute_not_exists() on it fails an UpdateItem and
    /// leaves the item intact, while the same guard on an absent name applies the write.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-attribute-not-exists-on-null-typed-attribute-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-behav-ddb-nullguard-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 60);

        var key = Item(("id", S("profile-3")));
        var original = Item(("id", S("profile-3")), ("nickname", Null()), ("visits", N("5")));
        await ddb.PutItemAsync(table, original);

        Task<UpdateItemResponse> Guarded(string name) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET visits = visits + :step",
            ConditionExpression = "attribute_not_exists(#a)",
            ExpressionAttributeNames = Names(("#a", name)),
            ExpressionAttributeValues = Item((":step", N("1"))),
            ReturnValuesOnConditionCheckFailure = ReturnValuesOnConditionCheckFailure.ALL_OLD,
            ReturnValues = ReturnValue.UPDATED_NEW,
        });

        Task<Dictionary<string, AttributeValue>?> Current() => ddb.ConsistentItem(table, key);

        var err = await Refusal(
            () => Guarded("nickname"),
            answer => $"UpdateItem was expected to fail its condition but returned {answer}");
        var (code, message) = err.CodeAndMessage();
        var old = err.OldItem() ?? [];
        Ensure(
            Py.Equal((code, message), ConditionFailed),
            $"attribute_not_exists on a NULL-typed attribute answered {Py.Repr(code)} / {Py.Repr(message)}");
        Ensure(Py.Equal(old, original), $"the failed guard reported the old item as {Py.Repr(old)}");
        var held = await Current();
        Ensure(Py.Equal(held, original), $"the failed guard still rewrote the item to {Py.Repr(held)}");

        var applied = await Guarded("email");
        Ensure(
            Py.Equal(applied.Attributes, Item(("visits", N("6")))),
            $"attribute_not_exists on an absent name returned {Py.Repr(applied.Attributes)}");
        var final = (await Current())!;
        Ensure(
            Py.Equal(final, Item(("id", S("profile-3")), ("nickname", Null()), ("visits", N("6")))),
            $"after the absent-name guard held, the item reads {Py.Repr(final)}");
        Ensure(
            Py.Equal(final["nickname"], Null()),
            $"the NULL-typed attribute changed to {Py.Repr(final.GetValueOrDefault("nickname"))}");
    }
}
