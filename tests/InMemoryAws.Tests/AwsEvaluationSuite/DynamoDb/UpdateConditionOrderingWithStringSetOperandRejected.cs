// Translated from behavioral/dynamodb/check_update_condition_ordering_with_string_set_operand_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-condition-ordering-with-string-set-operand-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateConditionOrderingWithStringSetOperandRejected
{
    private const string Check = "update-condition-ordering-with-string-set-operand-rejected";

    private static string SetOperand(string op) =>
        "1 validation error detected: Invalid ConditionExpression: Incorrect operand type for " +
        $"operator or function; operator or function: {op}, operand type: SS";

    /// <summary>
    /// An UpdateItem condition ordering a String Set with &lt;, &lt;=, &gt; or &gt;= is refused; a stored set
    /// against a String is merely false, and = between equal sets in any order lets the update land.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-condition-ordering-with-string-set-operand-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-behav-ddb-ssord-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.UntilActive(
            table,
            Math.Max(30.0, ctx.TimeLeftSeconds - 60.0),
            status => $"table still {Py.Repr(status)} at the deadline");

        var key = Item(("id", S("card-4")));
        var original = Item(("id", S("card-4")), ("colors", SS("blue", "red")), ("state", S("open")));
        await ddb.PutItemAsync(table, original);

        Task<UpdateItemResponse> Mark(string condition, AttributeValue operand) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET #st = :next",
            ConditionExpression = condition,
            ExpressionAttributeNames = Names(("#st", "state")),
            ExpressionAttributeValues = Item((":next", S("closed")), (":v", operand)),
        });

        Task<AwsError> Refused(Func<Task<UpdateItemResponse>> call) =>
            Refusal(call, answer => $"the update was expected to be refused but succeeded: {answer}");

        foreach (var op in new[] { "<", "<=", ">", ">=" })
        {
            var got = (await Refused(() => Mark($"colors {op} :v", SS("blue")))).CodeAndMessage();
            var want = ("ValidationException", SetOperand(op));
            Ensure(Py.Equal(got, want), $"'colors {op} :v' with a String Set operand gave {Py.Repr(got)}");
        }

        var failed = (await Refused(() => Mark("colors < :v", S("zzz")))).CodeAndMessage();
        Ensure(Py.Equal(failed, ConditionFailed), $"a stored String Set '<' a String operand gave {Py.Repr(failed)}");

        var stored = await ddb.ConsistentItem(table, key) ?? [];
        var rest = stored.Where(e => e.Key != "colors").ToDictionary(e => e.Key, e => e.Value, StringComparer.Ordinal);
        Ensure(
            Py.Equal(rest, Item(("id", S("card-4")), ("state", original["state"]))),
            $"refused conditional updates changed the item to {Py.Repr(stored)}");
        Ensure(
            Py.Equal(Sorted(stored.GetValueOrDefault("colors")?.SS), new[] { "blue", "red" }),
            $"refused conditional updates changed the String Set to {Py.Repr(stored.GetValueOrDefault("colors"))}");

        await Mark("colors = :v", SS("red", "blue"));
        var after = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(after["state"], S("closed")),
            $"'colors = :v' with the same members in another order left state {Py.Repr(after["state"])}");
        Ensure(
            Py.Equal(Sorted(after["colors"].SS), new[] { "blue", "red" }),
            $"the String Set changed to {Py.Repr(after["colors"])} though no update touched it");
    }
}
