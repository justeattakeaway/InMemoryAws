// Translated from behavioral/dynamodb/check_update_list_append_on_map_attribute_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-list-append-on-map-attribute-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateListAppendOnMapAttributeRejected
{
    private const string Check = "update-list-append-on-map-attribute-rejected";

    private const string LiteralType =
        "1 validation error detected: Invalid UpdateExpression: Incorrect operand type for " +
        "operator or function; operator or function: list_append, operand type: M";

    /// <summary>
    /// list_append refuses a stored map and a map literal as an operand, leaving the item as it was,
    /// while the same function on a stored list in that item appends the new elements.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.UpdateExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-list-append-on-map-attribute-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-behav-ddb-lamap-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.UntilActive(
            table,
            Math.Max(30.0, ctx.TimeLeftSeconds - 60.0),
            status => $"table still {Py.Repr(status)} at the deadline");

        var key = Item(("id", S("doc-7")));
        var original = Item(
            ("id", S("doc-7")),
            ("settings", M(("theme", S("dark")), ("size", N("12")))),
            ("steps", L(S("draft"))));
        await ddb.PutItemAsync(table, original);

        var got = (await Refusal(
            () => ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "SET settings = list_append(settings, :tail)",
                ExpressionAttributeValues = Item((":tail", L(S("extra")))),
            }),
            answer => $"the update was expected to be refused but succeeded: {answer}")).CodeAndMessage();
        Ensure(
            Py.Equal(got, ("ValidationException", IncorrectOperandType)),
            $"list_append with a stored map as its first operand gave {Py.Repr(got)}");

        got = (await Refusal(
            () => ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "SET steps = list_append(steps, :obj)",
                ExpressionAttributeValues = Item((":obj", M(("k", S("v"))))),
            }),
            answer => $"the update was expected to be refused but succeeded: {answer}")).CodeAndMessage();
        Ensure(
            Py.Equal(got, ("ValidationException", LiteralType)),
            $"list_append with a map literal as its second operand gave {Py.Repr(got)}");

        var stored = await ddb.ConsistentItem(table, key);
        Ensure(Py.Equal(stored, original), $"refused updates changed the item to {Py.Repr(stored)}");

        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET steps = list_append(steps, :tail)",
            ExpressionAttributeValues = Item((":tail", L(S("review"), S("publish")))),
        });
        var after = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(after["steps"], L(S("draft"), S("review"), S("publish"))),
            $"list_append on the stored list produced {Py.Repr(after["steps"])}");
        Ensure(
            Py.Equal(after["settings"], original["settings"]),
            $"the map attribute changed to {Py.Repr(after["settings"])} though no update touched it");
    }
}
