// Translated from behavioral/dynamodb/check_update_item_add_map_operand_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-add-map-operand-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemAddMapOperandRejected
{
    private const string Check = "update-item-add-map-operand-rejected";

    private static readonly (string, string) MapOperand = (
        "ValidationException",
        "1 validation error detected: Invalid UpdateExpression: Incorrect operand type for " +
        "operator or function; operator: ADD, operand type: MAP, typeSet: ALLOWED_FOR_ADD_OPERAND");

    private static readonly (string, string) StoredMap = ("ValidationException", IncorrectOperandType);

    /// <summary>
    /// UpdateItem ADD takes only a number or a set: a map operand is refused on a number or an
    /// absent attribute, a set onto a stored map is refused, and only number and set ADDs apply.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.UpdateExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-add-map-operand-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-behav-ddb-add-map-");
        await ddb.CreateKeyedTable(table, "acct", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.UntilActive(
            table,
            Math.Max(30.0, ctx.TimeLeftSeconds - 60.0),
            _ => $"table {table} is not ACTIVE before its wait expired");

        var key = Item(("acct", S("ledger-19")));
        var prefs = M(("tone", S("quiet")));
        await ddb.PutItemAsync(table, Item(("acct", S("ledger-19")), ("credits", N("7")), ("badges", SS("early")), ("prefs", prefs)));
        var bonus = M(("credits", N("1")));

        async Task<Dictionary<string, AttributeValue>> Current() => (await ddb.ConsistentItem(table, key))!;

        async Task<(string? Code, string? Message)> Rejection(string expression, Dictionary<string, AttributeValue> values) =>
            (await Refusal(
                () => ddb.UpdateItemAsync(new UpdateItemRequest
                {
                    TableName = table,
                    Key = key,
                    UpdateExpression = expression,
                    ExpressionAttributeValues = values,
                }),
                answer => $"the update was accepted when a refusal was expected: {answer}")).CodeAndMessage();

        var got = await Rejection("ADD credits :bonus", Item((":bonus", bonus)));
        Ensure(Py.Equal(got, MapOperand), $"ADD of a map onto a stored number answered {Py.Repr(got)}");
        got = await Rejection("ADD extras :bonus", Item((":bonus", bonus)));
        Ensure(Py.Equal(got, MapOperand), $"ADD of a map onto an absent attribute answered {Py.Repr(got)}");
        got = await Rejection("ADD prefs :more", Item((":more", NS("3"))));
        Ensure(Py.Equal(got, StoredMap), $"ADD of a number set onto a stored map answered {Py.Repr(got)}");

        var now = await Current();
        Ensure(
            Py.Equal(now, Item(("acct", S("ledger-19")), ("credits", N("7")), ("badges", SS("early")), ("prefs", prefs))),
            $"refused ADDs changed the item to {Py.Repr(now)}");

        // The legal neighbours: a number onto the number, a string set onto the string set.
        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "ADD credits :n, badges :s",
            ExpressionAttributeValues = Item((":n", N("5")), (":s", SS("veteran"))),
        });
        now = await Current();
        Ensure(Py.Equal(now["credits"], N("12")), $"ADD 5 onto 7 left credits {Py.Repr(now["credits"])}");
        Ensure(Py.Equal(Sorted(now["badges"].SS), new[] { "early", "veteran" }), $"badges are {Py.Repr(now["badges"])}");
        Ensure(Py.Equal(now["prefs"], prefs) && !now.ContainsKey("extras"), $"unrelated attributes changed: {Py.Repr(now)}");
    }
}
