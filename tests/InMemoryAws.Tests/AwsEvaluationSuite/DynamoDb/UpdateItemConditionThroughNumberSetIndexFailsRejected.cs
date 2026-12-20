// Translated from behavioral/dynamodb/check_update_item_condition_through_number_set_index_fails_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-condition-through-number-set-index-fails-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemConditionThroughNumberSetIndexFailsRejected
{
    private const string Check = "update-item-condition-through-number-set-index-fails-rejected";

    /// <summary>
    /// A condition reaching into a number set by index finds no attribute there: exists, equality
    /// and size tests fail the update with the item unchanged; attribute_not_exists holds.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-condition-through-number-set-index-fails-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-behav-ddb-nscond-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.UntilActive(table, BudgetSeconds(ctx), status => $"table never became ACTIVE; last status {Py.Repr(status)}");

        var key = Item(("id", S("batch-41")));
        var stored = Item(("id", S("batch-41")), ("sizes", NS("4", "9", "16")), ("state", S("open")));
        await ddb.PutItemAsync(table, stored);

        Task<UpdateItemResponse> Guarded(string condition, Dictionary<string, AttributeValue> values, string mark)
        {
            var all = new Dictionary<string, AttributeValue>(values) { [":mark"] = S(mark) };
            return ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "SET #st = :mark",
                ConditionExpression = condition,
                ExpressionAttributeNames = Names(("#st", "state")),
                ExpressionAttributeValues = all,
                ReturnValuesOnConditionCheckFailure = ReturnValuesOnConditionCheckFailure.ALL_OLD,
            });
        }

        var cases = new[]
        {
            ("attribute_exists(sizes[0])", Item()),
            ("sizes[0] = :four", Item((":four", N("4")))),
            ("size(sizes[0]) = :one", Item((":one", N("1")))),
        };
        foreach (var (condition, values) in cases)
        {
            var refusal = await Refusal(() => Guarded(condition, values, "closed"), answer => $"the conditional update was expected to fail but succeeded: {answer}");
            var codeMessage = refusal.CodeAndMessage();
            Ensure(Py.Equal(codeMessage, ConditionFailed), $"the condition {Py.Repr(condition)} answered {Py.Repr(codeMessage)}");
            Ensure(
                Py.Equal(WithSortedSets(refusal.OldItem()), WithSortedSets(stored)),
                $"the failed {Py.Repr(condition)} returned the old item {Py.Repr(refusal.OldItem())}");
        }

        var unchanged = await ddb.ConsistentItem(table, key);
        Ensure(Py.Equal(WithSortedSets(unchanged), WithSortedSets(stored)), $"the failed conditions changed the item to {Py.Repr(unchanged)}");

        await Guarded("attribute_not_exists(sizes[0])", Item(), "indexed-absent");
        var afterAbsent = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(WithSortedSets(afterAbsent), WithSortedSets(new Dictionary<string, AttributeValue>(stored) { ["state"] = S("indexed-absent") })),
            $"attribute_not_exists(sizes[0]) did not let the update through: {Py.Repr(afterAbsent)}");

        await Guarded("size(sizes) = :three", Item((":three", N("3"))), "counted");
        var final = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(WithSortedSets(final), WithSortedSets(new Dictionary<string, AttributeValue>(stored) { ["state"] = S("counted") })),
            $"size(sizes) = 3 over the whole set did not let the update through: {Py.Repr(final)}");
    }
}
