// Translated from behavioral/dynamodb/check_update_item_attribute_exists_holds_on_string_set_attribute.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-attribute-exists-holds-on-string-set-attribute</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemAttributeExistsHoldsOnStringSetAttribute
{
    private const string Check = "update-item-attribute-exists-holds-on-string-set-attribute";

    /// <summary>
    /// attribute_exists on a String Set attribute holds, so the guarded UpdateItem applies, while
    /// attribute_not_exists on it and attribute_exists on an absent name both fail the write.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-attribute-exists-holds-on-string-set-attribute")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-aess-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("pk", S("shelf-7")));
        string[] labels = ["amber", "teal", "violet"];
        await ddb.PutItemAsync(table, Item(("pk", S("shelf-7")), ("labels", SS(labels)), ("hits", N("4"))));

        Task<UpdateItemResponse> Bump(string condition) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET hits = hits + :one",
            ConditionExpression = condition,
            ExpressionAttributeValues = Item((":one", N("1"))),
            ReturnValues = ReturnValue.UPDATED_NEW,
            ReturnValuesOnConditionCheckFailure = ReturnValuesOnConditionCheckFailure.ALL_OLD,
        });

        Task<AwsError> Refused(Func<Task<UpdateItemResponse>> call) =>
            Refusal(call, answer => $"the conditional update was accepted: {answer}");

        var applied = await Bump("attribute_exists(labels)");
        Ensure(
            Py.Equal(applied.Attributes, Item(("hits", N("5")))),
            $"attribute_exists on a String Set returned {Py.Repr(applied.Attributes)}, " +
            "expected hits incremented to 5");

        var err = await Refused(() => Bump("attribute_not_exists(labels)"));
        Ensure(
            Py.Equal(err.CodeAndMessage(), ConditionFailed),
            $"attribute_not_exists on a present String Set gave {Py.Repr(err.CodeAndMessage())}");
        var old = err.OldItem();
        Ensure(
            old is not null && Py.Equal(old["hits"], N("5")) && Py.Equal(Sorted(old["labels"].SS), labels),
            $"the refused update reported the old item as {Py.Repr(old)}");

        err = await Refused(() => Bump("attribute_exists(colours)"));
        Ensure(
            Py.Equal(err.CodeAndMessage(), ConditionFailed),
            $"attribute_exists on a name the item lacks gave {Py.Repr(err.CodeAndMessage())}");

        var item = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(item["hits"], N("5")),
            $"hits is {Py.Repr(item["hits"])} after one applied and two refused updates, expected 5");
        Ensure(Py.Equal(Sorted(item["labels"].SS), labels), $"the String Set read back as {Py.Repr(item["labels"])}");
        Ensure(!item.ContainsKey("colours"), $"a refused condition added an attribute: {Py.Repr(item)}");
    }
}
