// Translated from behavioral/dynamodb/check_batch_write_item_vector_of_wrong_dimension_returned_unprocessed.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Globalization;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbBoundedWaits;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.batch-write-item-vector-of-wrong-dimension-returned-unprocessed</summary>
[Category("AwsEvaluationSuite")]
public sealed class BatchWriteItemVectorOfWrongDimensionReturnedUnprocessed
{
    private const string Check = "batch-write-item-vector-of-wrong-dimension-returned-unprocessed";
    private const int Dims = 3;
    private const string Index = "emb-idx";

    /// <summary>
    /// BatchWriteItem writes a batch's valid Puts and returns in UnprocessedItems only the Put whose
    /// vector exceeds the index's dimensions; resent alone that Put is a ValidationException, and with
    /// the right dimension it is written and served by the vector index.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.batch-write-item-vector-of-wrong-dimension-returned-unprocessed")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = FidelityContext.UniqueName("sim2real-batchvec-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = name,
            KeySchema = [new KeySchemaElement("pk", KeyType.HASH)],
            AttributeDefinitions = [new AttributeDefinition("pk", ScalarAttributeType.S)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            VectorIndexes =
            [
                new VectorIndex
                {
                    IndexName = Index,
                    VectorAttribute = new VectorAttributeDefinition { AttributeName = "emb" },
                    Dimensions = Dims,
                    DistanceFunction = VectorDistanceFunction.COSINE,
                    Projection = new Projection { ProjectionType = ProjectionType.ALL },
                },
            ],
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DropTableBackingOff(ddb, name));
        await Until(
            async () => (await ddb.DescribeTableAsync(name)).Table,
            t => t.TableStatus?.Value == "ACTIVE" && t.VectorIndexes is { Count: > 0 } indexes
                && indexes.All(i => i.IndexStatus?.Value == "ACTIVE"),
            Cap(ctx, 300.0, 30.0, 5.0),
            t => "table or vector index not ACTIVE in time: " +
                Py.Repr((t.TableStatus?.Value, (t.VectorIndexes ?? []).Select(i => (i.IndexName, i.IndexStatus?.Value)).ToList())));

        var oversized = PutOf("long", Floats(0, 0, 1, 0));
        var leftOver = await Write(
            ddb,
            new()
            {
                [name] =
                [
                    PutOf("alpha", Floats(1, 0, 0)),
                    oversized,
                    PutOf("gamma", Floats(0, 1, 0)),
                ],
            },
            "the mixed batch");
        Ensure(
            Py.Equal(BotoRequestItems(leftOver), new Dictionary<string, object?> { [name] = new[] { BotoWriteRequest(oversized) } }),
            $"expected only the four-element Put back as unprocessed, got {Py.Repr(BotoRequestItems(leftOver))}");
        Ensure(
            Py.Equal(await Stored(ddb, name, "alpha"), Item(("pk", S("alpha")), ("emb", Floats(1, 0, 0)))),
            "the valid Put 'alpha' of the batch was not written");
        Ensure(
            Py.Equal(await Stored(ddb, name, "gamma"), Item(("pk", S("gamma")), ("emb", Floats(0, 1, 0)))),
            "the valid Put 'gamma' of the batch was not written");
        Ensure(await Stored(ddb, name, "long") is null, "the four-element vector was written to the table");

        var (code, message) = await RefusedWith(
            () => ddb.BatchWriteItemAsync(new BatchWriteItemRequest { RequestItems = leftOver }),
            result => $"the lone Put was expected to be refused but succeeded: {result}");
        Ensure(code == "ValidationException", $"resending the unprocessed Put alone gave {Py.Repr(code)}");
        var expected =
            "One or more parameter values were invalid. Invalid size for parameter emb, " +
            $"Expected: {Dims}, Actual: 4 IndexName: {Index}";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");
        Ensure(await Stored(ddb, name, "long") is null, "the resent four-element vector was written");

        var remaining = await Write(ddb, new() { [name] = [PutOf("long", Floats(0, 0, 1))] }, "the corrected Put");
        Ensure(remaining is { Count: 0 }, $"the three-element Put came back unprocessed: {Py.Repr(BotoRequestItems(remaining))}");
        Ensure(
            Py.Equal(await Stored(ddb, name, "long"), Item(("pk", S("long")), ("emb", Floats(0, 0, 1)))),
            "the corrected Put 'long' was not written");

        await Until(
            async () => ((await ddb.SearchVectorsAsync(new SearchVectorsRequest
            {
                TableName = name,
                IndexName = Index,
                TopK = 1,
                SearchVector = [N("0"), N("0"), N("1")],
            })).SearchResults ?? []).Select(r => r.Item["pk"].S).ToList(),
            nearest => nearest.SequenceEqual(["long"]),
            Cap(ctx, 120.0, 30.0, 5.0),
            nearest => $"the nearest item to (0, 0, 1) stayed {Py.Repr(nearest)}");
    }

    private static AttributeValue Floats(params int[] values) =>
        L([.. values.Select(v => N(v.ToString(CultureInfo.InvariantCulture)))]);

    private static WriteRequest PutOf(string pk, AttributeValue vec) =>
        new() { PutRequest = new PutRequest { Item = Item(("pk", S(pk)), ("emb", vec)) } };

    private static Task<Dictionary<string, AttributeValue>?> Stored(IAmazonDynamoDB ddb, string name, string pk) =>
        ddb.ConsistentItem(name, Item(("pk", S(pk))));

    /// <summary>BatchWriteItem's UnprocessedItems; a refusal of the whole call fails naming <paramref name="step"/>.</summary>
    private static async Task<Dictionary<string, List<WriteRequest>>?> Write(
        IAmazonDynamoDB ddb, Dictionary<string, List<WriteRequest>> requestItems, string step)
    {
        var (response, error) = await FidelityContext.Capture(() => ddb.BatchWriteItemAsync(new BatchWriteItemRequest { RequestItems = requestItems }));
        return error is null
            ? response!.UnprocessedItems
            : throw Fail($"{step}: BatchWriteItem was refused whole with {Py.Repr(error.Code)}: {Py.Repr(error.Message)}");
    }
}
