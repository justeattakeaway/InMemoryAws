// Translated from behavioral/dynamodb/check_transact_condition_check_in_over_string_set_matches_by_set_equality.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbTransactChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.transact-condition-check-in-over-string-set-matches-by-set-equality</summary>
[Category("AwsEvaluationSuite")]
public sealed class TransactConditionCheckInOverStringSetMatchesBySetEquality
{
    private const string Check = "transact-condition-check-in-over-string-set-matches-by-set-equality";

    private static readonly (string?, string?) Cancelled = (
        "TransactionCanceledException",
        "Transaction cancelled, please refer cancellation reasons for specific reasons " +
        "[ConditionalCheckFailed, None]");

    /// <summary>
    /// A TransactWriteItems ConditionCheck with IN over a stored String Set holds when a listed set
    /// equals it in any order, so the sibling Put commits; listing only a subset and a superset fails.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.transact-condition-check-in-over-string-set-matches-by-set-equality")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-txin-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.UntilActive(table, Math.Max(30.0, ctx.TimeLeftSeconds - 40.0), _ => "the table was not ACTIVE before the wait ran out");

        var gateKey = Item(("id", S("gate")));
        await ddb.PutItemAsync(table, Item(("id", S("gate")), ("roles", SS("editor", "admin", "viewer"))));

        List<TransactWriteItem> Members(string grant, string[] first, string[] second) =>
        [
            new TransactWriteItem
            {
                ConditionCheck = new ConditionCheck
                {
                    TableName = table,
                    Key = gateKey,
                    ConditionExpression = "#r IN (:one, :two)",
                    ExpressionAttributeNames = Names(("#r", "roles")),
                    ExpressionAttributeValues = Item((":one", SS(first)), (":two", SS(second))),
                    ReturnValuesOnConditionCheckFailure = ReturnValuesOnConditionCheckFailure.ALL_OLD,
                },
            },
            new TransactWriteItem { Put = new Put { TableName = table, Item = Item(("id", S(grant)), ("ok", Bool(true))) } },
        ];

        await ddb.TransactWriteItemsAsync(new TransactWriteItemsRequest { TransactItems = Members("grant-a", ["guest"], ["viewer", "admin", "editor"]) });
        var granted = await ddb.ConsistentItem(table, Item(("id", S("grant-a"))));
        Ensure(
            Py.Equal(granted, Item(("id", S("grant-a")), ("ok", Bool(true)))),
            $"IN listing a set equal to the stored one did not let the Put commit: {Py.Repr(granted)}");

        var resp = await Refusal(
            () => ddb.TransactWriteItemsAsync(new TransactWriteItemsRequest { TransactItems = Members("grant-b", ["admin", "editor"], ["admin", "editor", "viewer", "x"]) }),
            answer => $"IN over a subset and a superset was treated as a match: {answer}");
        var got = resp.CodeAndMessage();
        Ensure(got == Cancelled, $"the unmatched IN answered {Py.Repr(got)}, expected {Py.Repr(Cancelled)}");
        var reasons = resp.BotoReasons() ?? [];
        Ensure(reasons.Count == 2 && Py.Equal(reasons[1], Reason("None")), $"reasons were {Py.Repr(reasons)}");
        var first = reasons[0];
        var firstCode = (first.GetValueOrDefault("Code") as string, first.GetValueOrDefault("Message") as string);
        Ensure(
            firstCode == ("ConditionalCheckFailed", "The conditional request failed"),
            $"the ConditionCheck reason was {Py.Repr(first)}");
        var oldRoles = (first.GetValueOrDefault("Item") as Dictionary<string, AttributeValue>)?.GetValueOrDefault("roles")?.SS ?? [];
        Ensure(oldRoles.ToHashSet(StringComparer.Ordinal).SetEquals(["editor", "admin", "viewer"]), $"ALL_OLD returned roles {Py.Repr(Sorted(oldRoles))}");
        var refused = await ddb.ConsistentItem(table, Item(("id", S("grant-b"))));
        Ensure(refused is null, $"the cancelled transaction wrote its Put: {Py.Repr(refused)}");
        var held = await ddb.ConsistentItem(table, gateKey);
        Ensure(held!["roles"].SS.ToHashSet(StringComparer.Ordinal).SetEquals(["editor", "admin", "viewer"]), $"the gate item is {Py.Repr(held)}");
    }
}
