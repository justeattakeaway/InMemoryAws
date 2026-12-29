// Translated from behavioral/dynamodb/check_update_item_vector_breaking_index_dimensions_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbVectorWriteChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-vector-breaking-index-dimensions-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemVectorBreakingIndexDimensionsRejected
{
    private const string Check = "update-item-vector-breaking-index-dimensions-rejected";
    private const int Dims = 3;
    private const string Index = "emb-idx";

    /// <summary>
    /// UpdateItem is checked against the vector index on the value it would store: a list_append
    /// past the index's dimensions or a string element is refused and the stored vector is unchanged,
    /// while a list_append that lands at the dimensions or a numeric in-place element set is indexed.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-vector-breaking-index-dimensions-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = FidelityContext.UniqueName("sim2real-updvec-");
        await ddb.CreateVectorTable(name, Check, Index, Dims, "COSINE", new Projection { ProjectionType = ProjectionType.ALL });
        ctx.OnCleanup(DropTableWaitingOutCreation(ddb, name));
        await AwaitVectorTableReady(ctx, ddb, name);

        Task<UpdateItemResponse> Update(string pk, string expression, Dictionary<string, AttributeValue> values) =>
            ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = name,
                Key = Item(("pk", S(pk))),
                UpdateExpression = expression,
                ExpressionAttributeValues = values,
            });

        Task<(string? Code, string? Message)> RefusedUpdate(string pk, string expression, Dictionary<string, AttributeValue> values) =>
            RefusedWith(
                () => Update(pk, expression, values),
                answer => $"the update was expected to be refused but succeeded: {answer}");

        await ddb.PutItemAsync(name, Item(("pk", S("bare")), ("note", S("no vector yet"))));
        await ddb.PutItemAsync(name, Item(("pk", S("east")), ("emb", Floats(1, 0, 0))));
        // An item without the vector attribute is never indexed, so only the vector-bearing item answers.
        await NearestBecomes(ctx, ddb, name, [1, 0, 0], ["east"]);

        var (code, message) = await RefusedUpdate("east", "SET emb = list_append(emb, :more)", Item((":more", Floats(0))));
        Ensure(code == "ValidationException", $"growing the vector to four elements gave {Py.Repr(code)}");
        Ensure(message == "Schema violation", $"the list_append refusal said {Py.Repr(message)}");
        Ensure(
            Py.Equal(await Stored(ddb, name, "east"), Item(("pk", S("east")), ("emb", Floats(1, 0, 0)))),
            "the refused list_append changed the stored vector");

        (code, message) = await RefusedUpdate("east", "SET emb[1] = :word", Item((":word", S("up"))));
        Ensure(code == "ValidationException", $"a string vector element gave {Py.Repr(code)}");
        Ensure(message == "Schema violation", $"the string element refusal said {Py.Repr(message)}");
        Ensure(
            Py.Equal(await Stored(ddb, name, "east"), Item(("pk", S("east")), ("emb", Floats(1, 0, 0)))),
            "the refused element update changed the stored vector");

        // The same list_append shape on the indexed attribute is accepted when the result has the
        // index's dimensions, so the refusal above is owed to the fourth element alone.
        await Update("bare", "SET emb = list_append(:head, :more)", Item((":head", Floats(0, 1)), (":more", Floats(0))));
        Ensure(
            Py.Equal(
                await Stored(ddb, name, "bare"),
                Item(("pk", S("bare")), ("note", S("no vector yet")), ("emb", Floats(0, 1, 0)))),
            "the list_append at the index's dimensions did not store (0, 1, 0)");
        await NearestBecomes(ctx, ddb, name, [0, 1, 0], ["bare", "east"]);

        await Update("east", "SET emb[0] = :z, emb[2] = :o", Item((":z", N("0")), (":o", N("1"))));
        Ensure(
            Py.Equal(await Stored(ddb, name, "east"), Item(("pk", S("east")), ("emb", Floats(0, 0, 1)))),
            "the element-wise update did not store (0, 0, 1)");
        await NearestBecomes(ctx, ddb, name, [0, 0, 1], ["east", "bare"]);
    }

    private static Task<Dictionary<string, AttributeValue>?> Stored(IAmazonDynamoDB ddb, string name, string pk) =>
        ddb.ConsistentItem(name, Item(("pk", S(pk))));

    /// <summary>Poll SearchVectors until the result keys equal <paramref name="want"/>, nearest first.</summary>
    private static async Task NearestBecomes(FidelityContext ctx, IAmazonDynamoDB ddb, string name, int[] query, string[] want)
    {
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(Cap(ctx, 120.0));
        while (true)
        {
            var results = (await ddb.SearchVectorsAsync(new SearchVectorsRequest
            {
                TableName = name,
                IndexName = Index,
                TopK = 5,
                SearchVector = SearchVector(query),
            })).SearchResults ?? [];
            var keys = results.Select(r => r.Item["pk"].S).ToList();
            if (keys.SequenceEqual(want))
            {
                return;
            }

            Ensure(FidelityTime.UtcNow < deadline, $"a search near {Py.Repr(query)} returned {Py.Repr(keys)}, expected {Py.Repr(want)}");
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
