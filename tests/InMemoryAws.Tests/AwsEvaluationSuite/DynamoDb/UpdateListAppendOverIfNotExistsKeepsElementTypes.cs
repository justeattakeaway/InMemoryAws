// Translated from behavioral/dynamodb/check_update_list_append_over_if_not_exists_keeps_element_types.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-list-append-over-if-not-exists-keeps-element-types</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateListAppendOverIfNotExistsKeepsElementTypes
{
    private const string Check = "update-list-append-over-if-not-exists-keeps-element-types";

    private const string Append = "SET journal = list_append(if_not_exists(journal, :empty), :entries)";

    private static AttributeValue[] First() =>
    [
        M(("step", N("1")), ("ok", Bool(true))),
        NS("4", "8"),
    ];

    private static AttributeValue[] Second() =>
    [
        Null(),
        L(S("inner"), N("2")),
    ];

    /// <summary>
    /// list_append(if_not_exists(l, :empty), :v) starts a list on an absent attribute and extends
    /// it later, keeping each element's map, set, null and list type; a set operand is refused.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.UpdateExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-list-append-over-if-not-exists-keeps-element-types")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-lappend-");
        await ddb.CreateKeyedTable(table, "stream", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.UntilActive(
            table,
            Math.Max(30.0, Math.Min(240.0, ctx.TimeLeftSeconds - 60.0)),
            status => $"table did not reach ACTIVE; it reads {Py.Repr(status)}");

        var key = Item(("stream", S("events")));

        async Task<AttributeValue> Journal()
        {
            var item = await ddb.ConsistentItem(table, key) ?? [];
            Ensure(item.ContainsKey("journal"), $"the item holds no journal attribute: {Py.Repr(item)}");
            return Canon(item["journal"]);
        }

        Dictionary<string, AttributeValue> Values(AttributeValue entries) =>
            Item((":empty", L()), (":entries", entries));

        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = Append,
            ExpressionAttributeValues = Values(L(First())),
        });
        var started = await Journal();
        Ensure(
            Py.Equal(started, Canon(L(First()))),
            $"the first append on an absent attribute stored {Py.Repr(started)}, expected {Py.Repr(First())}");

        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = Append,
            ExpressionAttributeValues = Values(L(Second())),
        });
        var extended = await Journal();
        Ensure(
            Py.Equal(extended, Canon(L([.. First(), .. Second()]))),
            $"the second append stored {Py.Repr(extended)}, expected the first entries then {Py.Repr(Second())}");

        var (code, message) = (await Refusal(
            () => ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = Append,
                ExpressionAttributeValues = Values(SS("x", "y")),
            }),
            answer => $"list_append was expected to be refused, but returned {answer}")).CodeAndMessage();
        const string expected =
            "1 validation error detected: Invalid UpdateExpression: Incorrect operand type for " +
            "operator or function; operator or function: list_append, operand type: SS";
        Ensure(
            Py.Equal((code, message), ("ValidationException", expected)),
            $"a string-set operand answered {Py.Repr(code)}: {Py.Repr(message)}; expected {Py.Repr(expected)}");
        var after = await Journal();
        Ensure(Py.Equal(after, extended), $"the refused append changed the journal to {Py.Repr(after)}");
    }

    /// <summary>The check's <c>_canon</c>: a typed value with its set members sorted, so equal sets compare equal.</summary>
    private static AttributeValue Canon(AttributeValue value) => value switch
    {
        { NS: not null } => NS([.. Sorted(value.NS)]),
        { SS: not null } => SS([.. Sorted(value.SS)]),
        { BS: not null } => BS([.. SortedBytes(value.BS)]),
        { L: not null } => L([.. value.L.Select(Canon)]),
        { M: not null } => new AttributeValue { M = value.M.ToDictionary(e => e.Key, e => Canon(e.Value), StringComparer.Ordinal) },
        _ => value,
    };
}
