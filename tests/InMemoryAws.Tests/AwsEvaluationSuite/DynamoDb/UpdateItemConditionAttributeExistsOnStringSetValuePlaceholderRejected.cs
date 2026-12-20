// Translated from behavioral/dynamodb/check_update_item_condition_attribute_exists_on_string_set_value_placeholder_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-condition-attribute-exists-on-string-set-value-placeholder-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemConditionAttributeExistsOnStringSetValuePlaceholderRejected
{
    private const string Check = "update-item-condition-attribute-exists-on-string-set-value-placeholder-rejected";

    /// <summary>
    /// attribute_exists needs a document path, so a String Set value placeholder is refused and the
    /// item stays put, while the same function on a path holding that String Set holds and applies.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-condition-attribute-exists-on-string-set-value-placeholder-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-aexss-");
        await ddb.CreateKeyedTable(table, "team", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("team", S("platform")));
        var roster = SS("kai", "noor", "ravi");
        var start = Item(("team", S("platform")), ("roster", roster), ("revision", N("1")));
        await ddb.PutItemAsync(table, start);

        async Task<Dictionary<string, AttributeValue>?> Current() => WithSortedSets(await ddb.ConsistentItem(table, key));

        var refused = await RefusedWith(
            () => ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "SET revision = revision + :step",
                ConditionExpression = "attribute_exists(:members)",
                ExpressionAttributeValues = Item((":members", roster), (":step", N("1"))),
            }),
            answer => $"the update was expected to be refused but returned {answer}");
        var pathRequired = (
            "ValidationException",
            "1 validation error detected: Invalid ConditionExpression: Operator or function requires a " +
            "document path; operator or function: attribute_exists");
        Ensure(Py.Equal(refused, pathRequired), $"attribute_exists on a String Set value answered {Py.Repr(refused)}");
        var unchanged = await Current();
        Ensure(Py.Equal(unchanged, WithSortedSets(start)), $"the refused update left the item as {Py.Repr(unchanged)}");

        var applied = await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET revision = revision + :step",
            ConditionExpression = "attribute_exists(#r)",
            ExpressionAttributeNames = Names(("#r", "roster")),
            ExpressionAttributeValues = Item((":step", N("1"))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        });
        Ensure(
            Py.Equal(applied.Attributes, Item(("revision", N("2")))),
            $"attribute_exists on the stored String Set path returned {Py.Repr(applied.Attributes)}");
        var final = await Current();
        Ensure(
            Py.Equal(final, WithSortedSets(Item(("team", S("platform")), ("roster", roster), ("revision", N("2"))))),
            $"after the path form applied the item read back as {Py.Repr(final)}");
    }
}
