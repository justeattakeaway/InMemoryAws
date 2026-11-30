// Translated from behavioral/dynamodb/check_create_table_vector_index_twenty_include_names_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.create-table-vector-index-twenty-include-names-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateTableVectorIndexTwentyIncludeNamesRejected
{
    private const string Check = "create-table-vector-index-twenty-include-names-rejected";
    private const double SettleBudgetSeconds = 600.0;

    private static CreateTableRequest TableSpec(string name, List<string> projected) => new()
    {
        TableName = name,
        KeySchema = [new("id", KeyType.HASH)],
        AttributeDefinitions = [new("id", ScalarAttributeType.S)],
        BillingMode = BillingMode.PAY_PER_REQUEST,
        VectorIndexes =
        [
            new VectorIndex
            {
                IndexName = "wide-ix",
                VectorAttribute = new VectorAttributeDefinition { AttributeName = "vec" },
                Dimensions = 2,
                DistanceFunction = "EUCLIDEAN",
                Projection = new Projection { ProjectionType = ProjectionType.INCLUDE, NonKeyAttributes = projected },
            },
        ],
        Tags = [new Tag { Key = "sim2real", Value = Check }],
    };

    /// <summary>Delete <paramref name="table"/>, backing off while its index build still holds it; gone is success.</summary>
    private static Func<Task> DropTable(IAmazonDynamoDB ddb, string table) => async () =>
    {
        var pause = 5.0;
        for (var attempt = 0; attempt < 10; attempt++)
        {
            try
            {
                await ddb.DeleteTableAsync(table);
                return;
            }
            catch (ResourceNotFoundException)
            {
                return;
            }
            catch (ResourceInUseException) when (attempt < 9)
            {
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 2, 60.0);
        }
    };

    /// <summary>
    /// CreateTable refuses a vector index INCLUDE projection of 20 names, as the 20-attribute limit
    /// counts one more, and creates no table; the same table with 19 names is created and described.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.create-table-vector-index-twenty-include-names-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        List<string> names = [.. Enumerable.Range(0, 20).Select(i => $"col{i:00}")];
        var refusedTable = FidelityContext.UniqueName("sim2real-behav-vwide-");
        ctx.OnCleanup(DropTable(ddb, refusedTable));
        var got = await DynamoDbTableChecks.RefusalOf(() => ddb.CreateTableAsync(TableSpec(refusedTable, names)),
            answer => $"the call was accepted where a refusal was expected: {answer}");
        (string?, string?) want = (
            "ValidationException",
            "One or more parameter values were invalid: Number of projected attributes for a vector "
            + "index exceeds limit of 20, number of projected attributes:21");
        Ensure(got == want, $"CreateTable with 20 vector NonKeyAttributes: expected {Py.Repr(want)}, got {Py.Repr(got)}");
        var absent = await ddb.DescribeTableRefusal(refusedTable);
        Ensure(absent == DynamoDbTableChecks.TableNotFound(refusedTable), $"the refused CreateTable left a table: {Py.Repr(absent)}");

        var createdTable = FidelityContext.UniqueName("sim2real-behav-vwide-");
        await ddb.CreateTableAsync(TableSpec(createdTable, names[..19]));
        ctx.OnCleanup(DropTable(ddb, createdTable));
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(SettleBudgetSeconds);
        List<VectorIndexDescription> indexes;
        while (true)
        {
            var tbl = (await ddb.DescribeTableAsync(createdTable)).Table;
            indexes = tbl.VectorIndexes ?? [];
            if (tbl.TableStatus?.Value == "ACTIVE" && indexes.Count > 0 && indexes[0].IndexStatus?.Value == "ACTIVE")
            {
                break;
            }

            if (FidelityTime.UtcNow > deadline)
            {
                throw Fail($"the 19-name vector table did not settle ACTIVE: {Py.Repr((tbl.TableStatus, indexes.Select(v => v.IndexStatus)))}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(3.0));
        }

        var projection = indexes[0].Projection;
        var indexNames = indexes.Select(v => v.IndexName).ToList();
        Ensure(indexNames.SequenceEqual(["wide-ix"]), $"described indexes {Py.Repr(indexNames)}");
        Ensure(projection?.ProjectionType?.Value == "INCLUDE", $"stored projection {Py.Repr(DynamoDbTableChecks.ProjectionDict(projection))}");
        Ensure(DynamoDbItemChecks.Sorted(projection?.NonKeyAttributes).SequenceEqual(names[..19]),
            $"stored NonKeyAttributes {Py.Repr(projection?.NonKeyAttributes)}, expected col00..col18");
    }
}
