// Translated from behavioral/dynamodb/check_update_add_onto_map_nested_string_leaf_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-add-onto-map-nested-string-leaf-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateAddOntoMapNestedStringLeafRejected
{
    private const string Check = "update-add-onto-map-nested-string-leaf-rejected";

    /// <summary>
    /// ADD of a Number onto a map member stored as a String is refused and the whole update,
    /// including a valid ADD beside it, is not applied; ADD onto the Number member increments it.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.UpdateExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-add-onto-map-nested-string-leaf-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-addleaf-");
        var budgetS = BudgetSeconds(ctx);

        await ddb.CreateKeyedTable(table, "acct", Check);
        ctx.OnCleanup(DropTableWithin(ddb, table, budgetS));
        await ddb.UntilActiveWithin(table, budgetS);

        var key = Item(("acct", S("ledger-7")));
        var stored = Item(
            ("acct", S("ledger-7")),
            ("stat_map", M(("tier_name", S("gold")), ("hit_count", N("4")))),
            ("run_total", N("10")));
        await ddb.PutItemAsync(table, stored);

        var got = await RefusedWith(
            () => ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "ADD stat_map.tier_name :n, run_total :n",
                ExpressionAttributeValues = Item((":n", N("2"))),
            }),
            answer => $"UpdateItem was expected to be refused but returned {answer}");
        Ensure(
            Py.Equal(got, ("ValidationException", IncorrectOperandType)),
            $"'ADD stat_map.tier_name :n, run_total :n' with stat_map.tier_name stored as S answered {Py.Repr(got)}, expected " +
            $"('ValidationException', {Py.Repr(IncorrectOperandType)})");
        var item = await ddb.ConsistentItem(table, key);
        Ensure(Py.Equal(item, stored), $"item after the refused ADD is {Py.Repr(item)}, expected {Py.Repr(stored)}");

        // Legal neighbour: the same nested ADD onto the Number member of the map applies.
        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "ADD stat_map.hit_count :n, run_total :n",
            ExpressionAttributeValues = Item((":n", N("2"))),
        });
        var final = await ddb.ConsistentItem(table, key);
        var want = Item(
            ("acct", S("ledger-7")),
            ("stat_map", M(("tier_name", S("gold")), ("hit_count", N("6")))),
            ("run_total", N("12")));
        Ensure(Py.Equal(final, want), $"item after 'ADD stat_map.hit_count :n, run_total :n' is {Py.Repr(final)}, expected {Py.Repr(want)}");
    }
}
