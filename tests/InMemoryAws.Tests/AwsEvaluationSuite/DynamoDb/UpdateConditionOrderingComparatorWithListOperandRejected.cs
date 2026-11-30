// Translated from behavioral/dynamodb/check_update_condition_ordering_comparator_with_list_operand_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-condition-ordering-comparator-with-list-operand-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateConditionOrderingComparatorWithListOperandRejected
{
    private const string Check = "update-condition-ordering-comparator-with-list-operand-rejected";

    /// <summary>
    /// An UpdateItem condition comparing a list attribute with &lt;, &lt;=, &gt; or &gt;= against a list
    /// value is refused for its operand type, while = on the same list and &lt; on a number apply.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-condition-ordering-comparator-with-list-operand-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = FidelityContext.UniqueName("sim2real-lstcmp-");
        await ddb.CreateKeyedTable(name, "player", Check);
        ctx.OnCleanup(DropTable(ddb, name, waitMaxAttempts: 60));
        await ddb.WaitForTableExists(name, delaySeconds: 2, maxAttempts: 60);

        var key = Item(("player", S("p-19")));
        var rounds = L(N("3"), N("11"), S("bonus"));
        await ddb.PutItemAsync(name, Item(("player", S("p-19")), ("score_log", rounds), ("stage_no", N("4"))));
        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = name,
            Key = key,
            UpdateExpression = "SET by_stage = :yes",
            ConditionExpression = "stage_no < :ceiling",
            ExpressionAttributeValues = Item((":yes", Bool(true)), (":ceiling", N("10"))),
        });

        string[] ops = ["<", "<=", ">", ">="];
        var refused = new Dictionary<string, (string? Code, string? Message)>(StringComparer.Ordinal);
        for (var i = 0; i < ops.Length; i++)
        {
            var op = ops[i];
            var mark = i;
            refused[op] = (await Refusal(
                () => ddb.UpdateItemAsync(new UpdateItemRequest
                {
                    TableName = name,
                    Key = key,
                    UpdateExpression = $"SET mark_{mark} = :yes",
                    ConditionExpression = $"score_log {op} :other",
                    ExpressionAttributeValues = Item((":yes", Bool(true)), (":other", L(N("3"), N("12")))),
                }),
                answer => $"expected a refusal, the call returned {answer}")).CodeAndMessage();
        }

        var expected = ops.ToDictionary(
            op => op,
            op => ((string?)"ValidationException", (string?)("1 validation error detected: Invalid ConditionExpression: Incorrect operand type" +
                $" for operator or function; operator or function: {op}, operand type: L")),
            StringComparer.Ordinal);
        Ensure(Py.Equal(refused, expected), $"ordering comparators on a list answered {Py.Repr(refused)}");

        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = name,
            Key = key,
            UpdateExpression = "SET by_equal = :yes",
            ConditionExpression = "score_log = :same",
            ExpressionAttributeValues = Item((":yes", Bool(true)), (":same", rounds)),
        });

        var item = (await ddb.ConsistentItem(name, key))!;
        var marks = Sorted(item.Keys.Where(k => k.StartsWith("mark_", StringComparison.Ordinal)));
        Ensure(marks.Count == 0, $"refused conditions still wrote {Py.Repr(marks)}");
        Ensure(Py.Equal(item.GetValueOrDefault("by_stage"), Bool(true)), $"stage_no < 10 did not apply: {Py.Repr(item)}");
        Ensure(Py.Equal(item.GetValueOrDefault("by_equal"), Bool(true)), $"score_log = same list did not apply: {Py.Repr(item)}");
        Ensure(Py.Equal(item["score_log"], rounds), $"the list changed to {Py.Repr(item["score_log"])}");
    }
}
