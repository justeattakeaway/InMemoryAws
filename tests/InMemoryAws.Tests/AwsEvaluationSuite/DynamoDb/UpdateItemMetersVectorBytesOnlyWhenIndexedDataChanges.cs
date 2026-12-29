// Translated from behavioral/dynamodb/check_update_item_meters_vector_bytes_only_when_indexed_data_changes.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemDicts;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbVectorWriteChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-meters-vector-bytes-only-when-indexed-data-changes</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemMetersVectorBytesOnlyWhenIndexedDataChanges
{
    private const string Check = "update-item-meters-vector-bytes-only-when-indexed-data-changes";
    private const int Dims = 4;
    private const string Index = "emb-cosine";
    private const double FloorBytes = 1024.0; // the documented minimum billable vector write

    /// <summary>
    /// UpdateItem with ReturnConsumedCapacity=INDEXES reports VectorWriteRequestBytes for a vector
    /// index only when the update changes the vector or a projected attribute of an indexed item;
    /// TOTAL omits the per-index map, and every metered and unmetered update still lands.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/VectorSearchMonitoring.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-meters-vector-bytes-only-when-indexed-data-changes")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = FidelityContext.UniqueName("sim2real-behav-ddb-updvec-");

        await ddb.CreateVectorTable(
            name, Check, Index, Dims, "COSINE", new Projection { ProjectionType = ProjectionType.INCLUDE, NonKeyAttributes = ["title"] });
        ctx.OnCleanup(DropTable(ddb, name, waitMaxAttempts: 120));
        await UntilIndexedTableReady(ctx, ddb, name);

        var key = Item(("pk", S("indexed")));
        await ddb.PutItemAsync(name, Spread(
            key,
            ("emb", Numbers("0.5", "0.25", "0.125", "1")),
            ("title", S("first title")),
            ("note", S("first note"))));
        var bareKey = Item(("pk", S("no-vector")));
        await ddb.PutItemAsync(name, Spread(bareKey, ("title", S("unindexed title"))));

        async Task<ConsumedCapacity> Update(
            Dictionary<string, AttributeValue> k, string expression, Dictionary<string, AttributeValue> values, ReturnConsumedCapacity? consumed = null)
        {
            var output = await ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = name,
                Key = k,
                UpdateExpression = expression,
                ExpressionAttributeValues = values,
                ReturnConsumedCapacity = consumed ?? ReturnConsumedCapacity.INDEXES,
            });
            Ensure(output.ConsumedCapacity is not null, "the response carries no ConsumedCapacity");
            return output.ConsumedCapacity;
        }

        var metered = new Dictionary<string, object?> { [Index] = new Dictionary<string, object?> { ["VectorWriteRequestBytes"] = FloorBytes } };

        var newVector = Numbers("1", "0", "0.5", "0.75");
        var cap = await Update(key, "SET emb = :v", Item((":v", newVector)));
        var perIndex = VectorIndexes(cap);
        Ensure(
            Py.Equal(perIndex, metered),
            $"an UpdateItem that replaces the {Dims}-dimension vector should meter the floor of " +
            $"{Py.Repr(FloorBytes)} bytes against {Index}; ConsumedCapacity.VectorIndexes was {Py.Repr(perIndex)}");

        cap = await Update(key, "SET note = :n", Item((":n", S("second note"))));
        Ensure(
            !(VectorIndexes(cap) ?? []).ContainsKey(Index),
            $"an update of the unprojected attribute note must not meter {Index}; " +
            $"ConsumedCapacity was {Repr(cap)}");
        Ensure(cap.CapacityUnits > 0, $"the table write itself was not metered: {Repr(cap)}");

        cap = await Update(key, "SET title = :t", Item((":t", S("second title"))));
        perIndex = VectorIndexes(cap);
        Ensure(
            Py.Equal(perIndex, metered),
            $"an update of the projected attribute title should meter {Index} at the floor; " +
            $"ConsumedCapacity.VectorIndexes was {Py.Repr(perIndex)}");

        cap = await Update(bareKey, "SET title = :t", Item((":t", S("still unindexed"))));
        Ensure(
            !(VectorIndexes(cap) ?? []).ContainsKey(Index),
            $"an item without the vector attribute is not in {Index}, so updating its projected " +
            $"attribute must not meter the index; ConsumedCapacity was {Repr(cap)}");

        var lastVector = Numbers("0", "1", "0", "0.5");
        cap = await Update(key, "SET emb = :v", Item((":v", lastVector)), ReturnConsumedCapacity.TOTAL);
        Ensure(
            cap.VectorIndexes is null,
            $"ReturnConsumedCapacity=TOTAL must not break capacity down per vector index: {Repr(cap)}");
        Ensure(cap.CapacityUnits > 0, $"TOTAL reported no table capacity: {Repr(cap)}");

        var stored = await ddb.ConsistentItem(name, key);
        var expected = Spread(key, ("emb", lastVector), ("title", S("second title")), ("note", S("second note")));
        Ensure(Py.Equal(stored, expected), $"the item after the updates is {Py.Repr(stored)}, expected {Py.Repr(expected)}");
        var bare = await ddb.ConsistentItem(name, bareKey);
        Ensure(
            Py.Equal(bare, Spread(bareKey, ("title", S("still unindexed")))),
            $"the unindexed item after its update is {Py.Repr(bare)}");
    }

    /// <summary>Poll DescribeTable until the table and its one vector index are ACTIVE.</summary>
    private static async Task UntilIndexedTableReady(FidelityContext ctx, IAmazonDynamoDB ddb, string name)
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
                throw Fail($"table status {Statuses(table)} never all ACTIVE");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary><c>cap.get('VectorIndexes')</c> as boto3 hands it back: each index with only the members present.</summary>
    private static Dictionary<string, Dictionary<string, object?>>? VectorIndexes(ConsumedCapacity cap) =>
        cap.VectorIndexes?.ToDictionary(e => e.Key, e => Shown(e.Value), StringComparer.Ordinal);

    private static Dictionary<string, object?> Shown(VectorCapacity capacity)
    {
        var shown = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (capacity.VectorSearchRequestBytes is not null)
        {
            shown["VectorSearchRequestBytes"] = capacity.VectorSearchRequestBytes;
        }

        if (capacity.VectorWriteRequestBytes is not null)
        {
            shown["VectorWriteRequestBytes"] = capacity.VectorWriteRequestBytes;
        }

        return shown;
    }

    private static string Repr(ConsumedCapacity cap)
    {
        var shown = DynamoDbItemKeyChecks.Shown(cap)!;
        if (cap.VectorIndexes is not null)
        {
            shown["VectorIndexes"] = VectorIndexes(cap);
        }

        return Py.Repr(shown);
    }
}
