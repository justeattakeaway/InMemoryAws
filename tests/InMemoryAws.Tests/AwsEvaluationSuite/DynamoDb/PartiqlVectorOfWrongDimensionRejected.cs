// Translated from behavioral/dynamodb/check_partiql_vector_of_wrong_dimension_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Globalization;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbVectorFilterChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.partiql-vector-of-wrong-dimension-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PartiqlVectorOfWrongDimensionRejected
{
    private const string Check = "partiql-vector-of-wrong-dimension-rejected";
    private const int Dims = 3;
    private const string Index = "emb-idx";

    /// <summary>
    /// PartiQL INSERT and UPDATE writing a vector of the wrong dimension for the table's vector index
    /// are refused without a write, a batch of statements fails only the offending one, and a correct
    /// INSERT is written and served by the index.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.partiql-vector-of-wrong-dimension-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = FidelityContext.UniqueName("sim2real-sqlvec-");
        await ddb.CreateVectorTable(
            name,
            Check,
            new VectorIndex
            {
                IndexName = Index,
                VectorAttribute = new VectorAttributeDefinition { AttributeName = "emb" },
                Dimensions = Dims,
                DistanceFunction = VectorDistanceFunction.COSINE,
                Projection = new Projection { ProjectionType = ProjectionType.ALL },
            },
            ("pk", ScalarAttributeType.S));
        ctx.OnCleanup(DropTableOnceAccepted(ddb, name, attempts: 8, maxPause: 20));
        await ddb.AwaitBuilt(
            name,
            CapSeconds(ctx, 300.0, reserve: 30.0),
            table => $"table or vector index not ACTIVE in time: {table}");

        Task<Dictionary<string, AttributeValue>?> Stored(string pk) => ddb.ConsistentItem(name, Item(("pk", S(pk))));

        static string Accepted(string result) => $"the statement was expected to be refused but succeeded: {result}";

        var insert = $"INSERT INTO \"{name}\" VALUE {{'pk': ?, 'emb': ?}}";
        var (code, message) = (await Refusal(
            () => ddb.ExecuteStatementAsync(new ExecuteStatementRequest { Statement = insert, Parameters = [S("pair"), Vector(1, 0)] }),
            Accepted)).CodeAndMessage();
        Ensure(code == "ValidationException", $"a two-element INSERT gave {Py.Repr(code)}: {Py.Repr(message)}");
        Ensure(message == SizeMessage(2), $"the INSERT refusal said {Py.Repr(message)}");
        Ensure(await Stored("pair") is null, "the refused INSERT wrote its item");

        await ddb.ExecuteStatementAsync(new ExecuteStatementRequest { Statement = insert, Parameters = [S("west"), Vector(1, 0, 0)] });
        Ensure(
            Py.Equal(await Stored("west"), Item(("pk", S("west")), ("emb", Vector(1, 0, 0)))),
            "the three-element INSERT was not written");

        var update = $"UPDATE \"{name}\" SET emb = ? WHERE pk = ?";
        (code, message) = (await Refusal(
            () => ddb.ExecuteStatementAsync(new ExecuteStatementRequest { Statement = update, Parameters = [Vector(0, 1, 0, 0), S("west")] }),
            Accepted)).CodeAndMessage();
        Ensure(code == "ValidationException", $"a four-element UPDATE gave {Py.Repr(code)}: {Py.Repr(message)}");
        Ensure(message == SizeMessage(4), $"the UPDATE refusal said {Py.Repr(message)}");
        Ensure(
            Py.Equal(await Stored("west"), Item(("pk", S("west")), ("emb", Vector(1, 0, 0)))),
            "the refused UPDATE changed the stored vector");

        var responses = (await ddb.BatchExecuteStatementAsync(new BatchExecuteStatementRequest
        {
            Statements =
            [
                new BatchStatementRequest { Statement = insert, Parameters = [S("south"), Vector(0, 1, 0)] },
                new BatchStatementRequest { Statement = insert, Parameters = [S("wide"), Vector(0, 0, 1, 1)] },
            ],
        })).Responses.Select(Shown).ToList();
        List<Dictionary<string, object?>> want =
        [
            new() { ["TableName"] = name },
            new()
            {
                ["TableName"] = name,
                ["Error"] = new Dictionary<string, object?> { ["Code"] = "ValidationError", ["Message"] = SizeMessage(4) },
            },
        ];
        Ensure(Py.Equal(responses, want), $"the statement batch answered {Py.Repr(responses)}, expected {Py.Repr(want)}");
        Ensure(
            Py.Equal(await Stored("south"), Item(("pk", S("south")), ("emb", Vector(0, 1, 0)))),
            "the valid statement of the batch was not written");
        Ensure(await Stored("wide") is null, "the four-element statement of the batch was written");

        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(CapSeconds(ctx, 120.0, reserve: 30.0));
        while (true)
        {
            var keys = await ddb.SearchedKeys(
                new SearchVectorsRequest { TableName = name, IndexName = Index, TopK = 5, SearchVector = [N("0"), N("1"), N("0")] },
                "pk");
            if (keys.SequenceEqual(["south", "west"]))
            {
                break;
            }

            Ensure(FidelityTime.UtcNow < deadline, $"a search near (0, 1, 0) returned {Py.Repr(keys)}");
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary><c>{"L": [{"N": str(v)} for v in values]}</c>.</summary>
    private static AttributeValue Vector(params int[] values) =>
        L([.. values.Select(v => N(v.ToString(CultureInfo.InvariantCulture)))]);

    private static string SizeMessage(int actual) =>
        "One or more parameter values are not valid. One or more parameter values were " +
        $"invalid . Invalid size for parameter emb, Expected: {Dims}, Actual: {actual}. " +
        $"IndexName: {Index}";

    /// <summary>A statement's answer as boto3 hands it back, with only the members present.</summary>
    private static Dictionary<string, object?> Shown(BatchStatementResponse response)
    {
        var shown = new Dictionary<string, object?>();
        if (response.TableName is not null)
        {
            shown["TableName"] = response.TableName;
        }

        if (response.Item is not null)
        {
            shown["Item"] = response.Item;
        }

        if (response.Error is { } error)
        {
            var shownError = new Dictionary<string, object?> { ["Code"] = error.Code?.Value, ["Message"] = error.Message };
            if (error.Item is not null)
            {
                shownError["Item"] = error.Item;
            }

            shown["Error"] = shownError;
        }

        return shown;
    }
}
