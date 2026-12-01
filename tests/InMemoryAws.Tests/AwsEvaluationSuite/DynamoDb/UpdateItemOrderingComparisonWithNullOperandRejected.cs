// Translated from behavioral/dynamodb/check_update_item_ordering_comparison_with_null_operand_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-ordering-comparison-with-null-operand-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemOrderingComparisonWithNullOperandRejected
{
    private const string Check = "update-item-ordering-comparison-with-null-operand-rejected";

    private static readonly string[] Ordering = ["<", "<=", ">", ">="];

    /// <summary>
    /// UpdateItem refuses &lt;, &lt;=, &gt; and &gt;= against a NULL value with ValidationException, on a
    /// present or absent key, while a stored NULL compared to a number is merely false.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-ordering-comparison-with-null-operand-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-nullcmp-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("pk", S("row")));
        var absentKey = Item(("pk", S("never-written")));
        var original = Item(("pk", S("row")), ("n", N("5")), ("gone", Null()), ("note", S("original")));
        var changed = new Dictionary<string, AttributeValue>(original) { ["note"] = S("changed") };
        await ddb.PutItemAsync(table, original);

        Task<Dictionary<string, AttributeValue>?> Read(Dictionary<string, AttributeValue> k) => ddb.ConsistentItem(table, k);

        Task<UpdateItemResponse> Update(
            Dictionary<string, AttributeValue> k, string condition, params (string Name, AttributeValue Value)[] values) =>
            ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = k,
                UpdateExpression = "SET note = :note",
                ConditionExpression = condition,
                ExpressionAttributeValues = Item([(":note", S("changed")), .. values]),
            });

        async Task<(string? Code, string? Message)> RefusalOf(Func<Task<UpdateItemResponse>> fn) =>
            (await Refusal(fn, answer => $"the update was expected to be refused but returned {answer}")).CodeAndMessage();

        // Legal neighbour: equality against a NULL value is accepted and matches the stored NULL.
        await Update(key, "gone = :nul", (":nul", Null()));
        var afterEq = await Read(key);
        Ensure(
            Py.Equal(afterEq, changed),
            $"'gone = :nul' with a NULL value should apply the update; item is {Py.Repr(afterEq)}");
        await ddb.PutItemAsync(table, original);

        foreach (var op in Ordering)
        {
            var want = (
                "ValidationException",
                "1 validation error detected: Invalid ConditionExpression: Incorrect operand type " +
                "for operator or function; " +
                $"operator or function: {op}, operand type: NULL");
            var got = await RefusalOf(() => Update(key, $"n {op} :nul", (":nul", Null())));
            Ensure(Py.Equal(got, want), $"'n {op} :nul' with a NULL value gave {Py.Repr(got)}, expected {Py.Repr(want)}");
            var gotAbsent = await RefusalOf(() => Update(absentKey, $"n {op} :nul", (":nul", Null())));
            Ensure(
                Py.Equal(gotAbsent, want),
                $"'n {op} :nul' on an absent key gave {Py.Repr(gotAbsent)}, expected {Py.Repr(want)}");
        }

        // A stored NULL is only known at evaluation time: the comparison is false, not invalid.
        var stored = await RefusalOf(() => Update(key, "gone < :ten", (":ten", N("10"))));
        Ensure(
            Py.Equal(stored, ConditionFailed),
            $"'gone < :ten' against a stored NULL gave {Py.Repr(stored)}");

        var held = await Read(key);
        Ensure(Py.Equal(held, original), $"refused updates changed the item to {Py.Repr(held)}, expected {Py.Repr(original)}");
        var phantom = await Read(absentKey);
        Ensure(phantom is null, $"a refused update on an absent key created {Py.Repr(phantom)}");

        await Update(key, "n < :ten", (":ten", N("10")));
        var final = await Read(key);
        Ensure(
            Py.Equal(final, changed),
            $"'n < :ten' with a number value should apply the update; item is {Py.Repr(final)}");
    }
}
