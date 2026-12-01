// Translated from behavioral/dynamodb/check_update_item_ordering_comparison_against_binary_set_operand_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-ordering-comparison-against-binary-set-operand-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemOrderingComparisonAgainstBinarySetOperandRejected
{
    private const string Check = "update-item-ordering-comparison-against-binary-set-operand-rejected";

    private static readonly string[] OrderingOperators = ["<", "<=", ">", ">="];

    /// <summary>
    /// A condition comparing a binary set with &lt;, &lt;=, &gt; or &gt;= is refused as a type error, the item
    /// is left as it was, and the same update conditioned on = against the set (in any order) applies.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-ordering-comparison-against-binary-set-operand-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-bsord-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(() => DropTable(ddb, table, waitMaxAttempts: WaiterAttempts(ctx))());
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: WaiterAttempts(ctx));

        var key = Item(("id", S("blob-holder")));
        byte[][] stored = [[0x0a, 0x0b], [0xfe]];
        await ddb.PutItemAsync(table, Item(("id", S("blob-holder")), ("chunks", BS(stored)), ("rev", N("1"))));

        foreach (var op in OrderingOperators)
        {
            var (code, message) = (await Refusal(
                () => ddb.UpdateItemAsync(new UpdateItemRequest
                {
                    TableName = table,
                    Key = key,
                    UpdateExpression = "SET rev = :next",
                    ConditionExpression = $"chunks {op} :probe",
                    ExpressionAttributeValues = Item((":next", N("99")), (":probe", BS(stored))),
                }),
                answer => $"the update was expected to be refused but was accepted: {answer}")).CodeAndMessage();
            var expected =
                "1 validation error detected: Invalid ConditionExpression: " +
                "Incorrect operand type for operator or function; " +
                $"operator or function: {op}, operand type: BS";
            Ensure(
                Py.Equal((code, message), ("ValidationException", expected)),
                $"comparing a binary set with {Py.Repr(op)} answered {Py.Repr((code, message))}, " +
                $"expected {Py.Repr(("ValidationException", expected))}");
        }

        var afterRefusals = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(afterRefusals["rev"], N("1")),
            $"a refused conditional update still changed rev to {Py.Repr(afterRefusals["rev"])}");
        Ensure(
            Py.Equal(SortedBytes(afterRefusals["chunks"].BS), SortedBytes(stored)),
            $"the binary set changed under refused updates: {Py.Repr(afterRefusals["chunks"])}");

        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET rev = :next",
            ConditionExpression = "chunks = :probe",
            ExpressionAttributeValues = Item((":next", N("2")), (":probe", BS([.. Enumerable.Reverse(stored)]))),
        });
        var applied = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(applied["rev"], N("2")),
            "an equality condition on the same binary set did not let the update apply: " +
            $"rev is {Py.Repr(applied["rev"])}, expected 2");
    }

    /// <summary>The check's <c>_waiter_config</c> attempts: sized from the time left, never below 5.</summary>
    private static int WaiterAttempts(FidelityContext ctx) =>
        Math.Max(5, (int)(Math.Max(0.0, ctx.TimeLeftSeconds - 60.0) / 2));
}
