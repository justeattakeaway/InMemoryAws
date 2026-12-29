// Translated from behavioral/dynamodb/check_update_item_vector_of_wrong_dimension_count_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemDicts;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbVectorWriteChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-vector-of-wrong-dimension-count-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemVectorOfWrongDimensionCountRejected
{
    private const string Check = "update-item-vector-of-wrong-dimension-count-rejected";
    private const int Dims = 3;
    private const string Index = "emb-euclid";

    /// <summary>
    /// UpdateItem refuses with ValidationException a SET, or a list_append, that leaves the indexed
    /// vector with a dimension count other than the index's; nothing in the refused update is applied,
    /// while the same update with the right count succeeds.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/VectorSearchWorkingWith.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-vector-of-wrong-dimension-count-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = FidelityContext.UniqueName("sim2real-behav-ddb-vecdim-");
        await ddb.CreateVectorTable(name, Check, Index, Dims, "EUCLIDEAN", new Projection { ProjectionType = ProjectionType.KEYS_ONLY });
        ctx.OnCleanup(DropTable(ddb, name, waitMaxAttempts: 120));
        await UntilReady(ctx, ddb, name);

        var key = Item(("pk", S("doc")));
        var original = Spread(key, ("emb", Numbers("1", "2", "3")), ("rev", N("1")));
        await ddb.PutItemAsync(name, original);

        Task<Dictionary<string, AttributeValue>?> Read() => ddb.ConsistentItem(name, key);

        Task<UpdateItemResponse> Update(string expression, Dictionary<string, AttributeValue> values) =>
            ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = name,
                Key = key,
                UpdateExpression = expression,
                ExpressionAttributeValues = values,
            });

        Task<(string? Code, string? Message)> RefusedUpdate(string expression, Dictionary<string, AttributeValue> values) =>
            RefusedWith(
                () => Update(expression, values),
                answer => $"expected the update to be refused, but it succeeded: {answer}");

        var @short = Numbers("4", "5");
        var got = await RefusedUpdate("SET emb = :v, rev = :r", Item((":v", @short), (":r", N("2"))));
        (string?, string?) expected = (
            "ValidationException",
            "One or more parameter values were invalid. Invalid size for parameter emb, " +
            $"Expected: {Dims}, Actual: 2 IndexName: {Index}");
        Ensure(got == expected, $"a 2-element vector SET gave {Py.Repr(got)}, expected {Py.Repr(expected)}");
        var afterShort = await Read();
        Ensure(Py.Equal(afterShort, original), $"the refused SET changed the item: {Py.Repr(afterShort)}");

        var @long = Numbers("4", "5", "6", "7");
        got = await RefusedUpdate("SET emb = :v, rev = :r", Item((":v", @long), (":r", N("2"))));
        expected = (
            "ValidationException",
            "One or more parameter values were invalid. Invalid size for parameter emb, " +
            $"Expected: {Dims}, Actual: {Dims + 1} IndexName: {Index}");
        Ensure(got == expected, $"a {Dims + 1}-element vector SET gave {Py.Repr(got)}, expected {Py.Repr(expected)}");
        var afterLong = await Read();
        Ensure(Py.Equal(afterLong, original), $"the refused long SET changed the item: {Py.Repr(afterLong)}");

        got = await RefusedUpdate("SET emb = list_append(emb, :more), rev = :r", Item((":more", Numbers("9")), (":r", N("3"))));
        // A vector made too long by the expression itself, not by a sent value, is refused with a
        // generic schema message rather than the per-parameter size message.
        expected = ("ValidationException", "Schema violation");
        Ensure(got == expected, $"a list_append to {Dims + 1} elements gave {Py.Repr(got)}, expected {Py.Repr(expected)}");
        var afterAppend = await Read();
        Ensure(Py.Equal(afterAppend, original), $"the refused list_append changed the item: {Py.Repr(afterAppend)}");

        var right = Numbers("4", "5", "6");
        await Update("SET emb = :v, rev = :r", Item((":v", right), (":r", N("2"))));
        var stored = await Read();
        Ensure(
            Py.Equal(stored, Spread(key, ("emb", right), ("rev", N("2")))),
            $"the {Dims}-element update did not land as sent: {Py.Repr(stored)}");
    }

    /// <summary>Poll until the table and its vector index are both ACTIVE.</summary>
    private static async Task UntilReady(FidelityContext ctx, IAmazonDynamoDB ddb, string name)
    {
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(Math.Max(10.0, ctx.TimeLeftSeconds - 90.0));
        while (true)
        {
            var table = (await ddb.DescribeTableAsync(name)).Table;
            if (IsSettled(table) && table.VectorIndexes.Count == 1)
            {
                return;
            }

            if (FidelityTime.UtcNow > deadline)
            {
                throw Fail($"table {Statuses(table)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
