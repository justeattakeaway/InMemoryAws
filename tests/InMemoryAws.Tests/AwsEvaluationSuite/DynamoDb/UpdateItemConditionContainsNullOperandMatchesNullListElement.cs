// Translated from behavioral/dynamodb/check_update_item_condition_contains_null_operand_matches_null_list_element.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemDicts;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-condition-contains-null-operand-matches-null-list-element</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemConditionContainsNullOperandMatchesNullListElement
{
    private const string Check = "update-item-condition-contains-null-operand-matches-null-list-element";

    /// <summary>
    /// contains(list, :v) with a NULL operand holds for a List holding a NULL element, so the
    /// UpdateItem applies; it fails on a List without one and on an attribute stored as NULL.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-condition-contains-null-operand-matches-null-list-element")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-cnull-");
        await ddb.CreateKeyedTable(table, "ref", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("ref", S("survey-4")));
        var stored = Spread(
            key,
            ("answers", L(S("yes"), Null(), N("3"))),
            ("complete", L(S("yes"), N("3"))),
            ("skipped", Null()),
            ("marks", SS("init")));
        await ddb.PutItemAsync(table, stored);

        Task<UpdateItemResponse> Mark(string path, AttributeValue operand, string label) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "ADD #m :label",
            ConditionExpression = "contains(#p, :v)",
            ExpressionAttributeNames = Names(("#m", "marks"), ("#p", path)),
            ExpressionAttributeValues = Item((":label", SS(label)), (":v", operand)),
        });

        Task<(string? Code, string? Message)> RefusedMark(string path, AttributeValue operand, string label) => RefusedWith(
            () => Mark(path, operand, label),
            answer => $"the conditional update was applied: {answer}");

        var got = await RefusedMark("complete", Null(), "complete-null");
        Ensure(got == ConditionFailed, $"contains(complete, NULL) on a List with no NULL element answered {Py.Repr(got)}");
        got = await RefusedMark("skipped", S("yes"), "skipped-string");
        Ensure(got == ConditionFailed, $"contains(skipped, 'yes') on an attribute stored as NULL answered {Py.Repr(got)}");
        got = await RefusedMark("skipped", Null(), "skipped-null");
        Ensure(got == ConditionFailed, $"contains(skipped, NULL) on an attribute stored as NULL answered {Py.Repr(got)}");

        var unchanged = await ddb.ConsistentItem(table, key);
        Ensure(Py.Equal(unchanged, stored), $"three refused updates left the item as {Py.Repr(unchanged)}");

        await Mark("answers", Null(), "answers-null");
        await Mark("answers", N("3"), "answers-number");

        var final = (await ddb.ConsistentItem(table, key))!;
        string[] want = ["init", "answers-null", "answers-number"];
        Ensure(
            final["marks"].SS.ToHashSet().SetEquals(want),
            $"marks is {Py.Repr(Sorted(final["marks"].SS))}, expected {Py.Repr(Sorted(want))}");
        Ensure(
            Py.Equal(final, Spread(stored, ("marks", final["marks"]))),
            $"the guarded updates changed attributes other than marks: {Py.Repr(final)}");
    }
}
