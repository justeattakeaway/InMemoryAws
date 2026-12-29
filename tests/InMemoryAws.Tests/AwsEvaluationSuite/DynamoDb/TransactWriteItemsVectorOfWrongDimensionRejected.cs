// Translated from behavioral/dynamodb/check_transact_write_items_vector_of_wrong_dimension_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbTransactChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbVectorWriteChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.transact-write-items-vector-of-wrong-dimension-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class TransactWriteItemsVectorOfWrongDimensionRejected
{
    private const string Check = "transact-write-items-vector-of-wrong-dimension-rejected";
    private const int Dims = 3;
    private const string Index = "emb-idx";

    /// <summary>
    /// A transaction whose one Put carries a vector of the wrong dimension for the table's vector
    /// index is refused whole: its valid sibling Put is not written, and the corrected transaction
    /// then writes both items, which the index serves.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.transact-write-items-vector-of-wrong-dimension-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = FidelityContext.UniqueName("sim2real-txvec-");
        await ddb.CreateVectorTable(name, Check, Index, Dims, "COSINE", new Projection { ProjectionType = ProjectionType.ALL });
        ctx.OnCleanup(DropTableWaitingOutCreation(ddb, name));
        await AwaitVectorTableReady(ctx, ddb, name);

        Task<TransactWriteItemsResponse> WritePair(AttributeValue north, AttributeValue @short) =>
            ddb.TransactWriteItemsAsync(new TransactWriteItemsRequest
            {
                TransactItems = [PutVector(name, "north", north), PutVector(name, "short", @short)],
            });

        var refusal = await Refusal(
            () => WritePair(Floats(1, 0, 0), Floats(0, 1)),
            answer => $"the write was expected to be refused but succeeded: {answer}");
        var (code, message) = refusal.CodeAndMessage();
        Ensure(code == "TransactionCanceledException", $"the short vector in a transaction gave {Py.Repr(code)}: {Py.Repr(message)}");
        const string Expected = "Transaction cancelled, please refer cancellation reasons for specific reasons " +
            "[None, ValidationError]";
        Ensure(message == Expected, $"expected message {Py.Repr(Expected)}, got {Py.Repr(message)}");
        var reasons = refusal.BotoReasons();
        var want = new List<Dictionary<string, object?>>
        {
            Reason("None"),
            Reason(
                "ValidationError",
                "One or more parameter values are not valid. One or more parameter values " +
                "were invalid . Invalid size for parameter emb, " +
                $"Expected: {Dims}, Actual: 2. IndexName: {Index}"),
        };
        Ensure(Py.Equal(reasons, want), $"expected cancellation reasons {Py.Repr(want)}, got {Py.Repr(reasons)}");
        Ensure(await Stored(ddb, name, "north") is null, "the valid Put of a refused transaction was written");
        Ensure(await Stored(ddb, name, "short") is null, "the short-vector Put of a refused transaction was written");

        await WritePair(Floats(1, 0, 0), Floats(0, 1, 0));
        foreach (var (pk, vector) in new[] { ("north", Floats(1, 0, 0)), ("short", Floats(0, 1, 0)) })
        {
            var item = await Stored(ddb, name, pk);
            Ensure(Py.Equal(item, Item(("pk", S(pk)), ("emb", vector))), $"{Py.Repr(pk)} read back as {Py.Repr(item)}");
        }

        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(Cap(ctx, 120.0));
        List<string> found;
        while (true)
        {
            var results = (await ddb.SearchVectorsAsync(new SearchVectorsRequest
            {
                TableName = name,
                IndexName = Index,
                TopK = 5,
                SearchVector = SearchVector(0, 1, 0),
            })).SearchResults ?? [];
            found = [.. results.Select(r => r.Item["pk"].S)];
            if (Sorted(found).SequenceEqual(["north", "short"]))
            {
                break;
            }

            Ensure(FidelityTime.UtcNow < deadline, $"the index served {Py.Repr(found)}, expected north and short");
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        Ensure(found[0] == "short", $"the nearest item to (0, 1, 0) was {Py.Repr(found[0])}, expected 'short'");
    }

    private static Task<Dictionary<string, AttributeValue>?> Stored(IAmazonDynamoDB ddb, string name, string pk) =>
        ddb.ConsistentItem(name, Item(("pk", S(pk))));

    private static TransactWriteItem PutVector(string name, string pk, AttributeValue vector) =>
        new() { Put = new Put { TableName = name, Item = Item(("pk", S(pk)), ("emb", vector)) } };
}
