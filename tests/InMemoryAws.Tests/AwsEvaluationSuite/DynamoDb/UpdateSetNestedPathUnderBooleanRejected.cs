// Translated from behavioral/dynamodb/check_update_set_nested_path_under_boolean_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-set-nested-path-under-boolean-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateSetNestedPathUnderBooleanRejected
{
    private const string Check = "update-set-nested-path-under-boolean-rejected";

    private const string BadPath = "The document path provided in the update expression is invalid for update";

    /// <summary>
    /// SET through a nested path whose parent is a stored BOOL is refused as an invalid document
    /// path and changes nothing, while the same nested SET under a Map parent applies.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-set-nested-path-under-boolean-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = await OpenTable(ctx, ddb);
        var key = Item(("id", S("profile-3")));
        var original = Item(("id", S("profile-3")), ("enabled", Bool(true)), ("prefs", M()));
        await ddb.PutItemAsync(table, original);

        Func<Task<UpdateItemResponse>> SetNested(string parent) => () => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET #p.#c = :v",
            ExpressionAttributeNames = Names(("#p", parent), ("#c", "mode")),
            ExpressionAttributeValues = Item((":v", S("dark"))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        });

        var (code, message) = (await Refusal(
            SetNested("enabled"),
            answer => $"expected the update to be refused, but it returned {answer}")).CodeAndMessage();
        Ensure(
            Py.Equal((code, message), ("ValidationException", BadPath)),
            $"SET enabled.mode with enabled stored as BOOL answered {Py.Repr(code)} ({Py.Repr(message)}), " +
            $"expected ValidationException {Py.Repr(BadPath)}");

        var unchanged = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(unchanged, original),
            $"the refused update still changed the item: {Py.Repr(unchanged)}, expected {Py.Repr(original)}");

        var applied = await SetNested("prefs")();
        Ensure(
            Py.Equal(applied.Attributes, Item(("prefs", M(("mode", S("dark")))))),
            $"SET prefs.mode under a Map parent returned {Py.Repr(applied.Attributes)}");

        var final = await ddb.ConsistentItem(table, key);
        var expected = Item(("id", S("profile-3")), ("enabled", Bool(true)), ("prefs", M(("mode", S("dark")))));
        Ensure(Py.Equal(final, expected), $"a consistent read returned {Py.Repr(final)}, expected {Py.Repr(expected)}");
    }

    /// <summary>The check's <c>_open_table</c>: an on-demand table keyed by a string <c>id</c>, ACTIVE, its delete registered.</summary>
    private static async Task<string> OpenTable(FidelityContext ctx, IAmazonDynamoDB ddb)
    {
        var name = FidelityContext.UniqueName("sim2real-boolpath-");
        await ddb.CreateKeyedTable(name, "id", Check);
        ctx.OnCleanup(DropTable(ddb, name, waitMaxAttempts: 60));
        await ddb.UntilActive(
            name,
            Math.Max(30.0, Math.Min(240.0, ctx.TimeLeftSeconds - 60.0)),
            status => $"table {name} still {Py.Repr(status)} when its wait ran out");
        return name;
    }
}
