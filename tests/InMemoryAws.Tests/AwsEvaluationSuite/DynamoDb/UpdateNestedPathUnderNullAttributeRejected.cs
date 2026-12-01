// Translated from behavioral/dynamodb/check_update_nested_path_under_null_attribute_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-nested-path-under-null-attribute-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateNestedPathUnderNullAttributeRejected
{
    private const string Check = "update-nested-path-under-null-attribute-rejected";

    private const string InvalidForUpdate = "The document path provided in the update expression is invalid for update";

    /// <summary>
    /// A nested SET or REMOVE path whose parent holds NULL is refused and the NULL stays,
    /// while a condition may name that path; once the parent is a Map the same SET succeeds.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-nested-path-under-null-attribute-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-nullpath-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.UntilActive(
            table,
            Math.Max(30.0, Math.Min(240.0, ctx.TimeLeftSeconds - 60.0)),
            _ => "table did not become ACTIVE");

        var key = Item(("id", S("profile")));
        await ddb.PutItemAsync(table, Item(("id", S("profile")), ("prefs", Null()), ("seen", N("0"))));
        var color = Item((":c", S("teal")));

        var (code, message) = (await Refusal(
            () => ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "SET prefs.color = :c",
                ExpressionAttributeValues = color,
            }),
            answer => $"the update went through where a refusal was expected: {answer}")).CodeAndMessage();
        Ensure(
            Py.Equal((code, message), ("ValidationException", InvalidForUpdate)),
            $"SET prefs.color with prefs stored as NULL answered {Py.Repr(code)} {Py.Repr(message)}");
        (code, message) = (await Refusal(
            () => ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "REMOVE prefs.color",
            }),
            answer => $"the update went through where a refusal was expected: {answer}")).CodeAndMessage();
        Ensure(
            Py.Equal((code, message), ("ValidationException", InvalidForUpdate)),
            $"REMOVE prefs.color with prefs stored as NULL answered {Py.Repr(code)} {Py.Repr(message)}");

        var stored = (await ddb.ConsistentItem(table, key))!;
        Ensure(Py.Equal(stored["prefs"], Null()), $"refused updates changed prefs to {Py.Repr(stored["prefs"])}");

        // A condition reading the same nested path is legal and finds nothing there.
        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET seen = :one",
            ConditionExpression = "attribute_not_exists(prefs.color)",
            ExpressionAttributeValues = Item((":one", N("1"))),
        });

        // Restore a container under prefs, then the identical SET is accepted.
        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET prefs = :empty",
            ExpressionAttributeValues = Item((":empty", M())),
        });
        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET prefs.color = :c",
            ExpressionAttributeValues = color,
        });
        var final = (await ddb.ConsistentItem(table, key))!;
        Ensure(Py.Equal(final["prefs"], M(("color", S("teal")))), $"prefs ended as {Py.Repr(final["prefs"])}");
        Ensure(Py.Equal(final["seen"], N("1")), $"the condition on prefs.color left seen at {Py.Repr(final["seen"])}");
    }
}
