// Translated from behavioral/dynamodb/check_ddb_gsi_put_item_loop_reaches_the_same_estate_as_batch_write_item.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.GsiEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-gsi-put-item-loop-reaches-the-same-estate-as-batch-write-item</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbGsiPutItemLoopReachesTheSameEstateAsBatchWriteItem
{
    private const string Check = "ddb-gsi-put-item-loop-reaches-the-same-estate-as-batch-write-item";

    /// <summary>
    /// Twenty PutItems and one BatchWriteItem of the same rows leave two tables with identical items
    /// and identical counts in every GSI, so the batch path must maintain indexes too.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-gsi-put-item-loop-reaches-the-same-estate-as-batch-write-item")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var looped = await CreateTable(ctx, Check, "sim2real-ddbgsi-loop-");
        var batched = await CreateTable(ctx, Check, "sim2real-ddbgsi-btch-");

        foreach (var row in Records)
        {
            await ddb.PutItemAsync(looped, ItemOf(row));
        }

        await Seed(ctx, batched);

        var left = await ReadAll(ddb, looped);
        var right = await ReadAll(ddb, batched);
        Ensure(left.Count == Records.Count, $"the PutItem-loop table holds {left.Count} items, expected {Records.Count}");
        Ensure(
            Same(left, right),
            $"the two write routes disagree: the loop produced {Py.Repr(Sorted(left))} and the batch " +
            $"{Py.Repr(Sorted(right))}");
        var want = Records.ToDictionary(r => (r.ContentId, r.TaskId), ItemOf);
        Ensure(Same(left, want), $"the looped state is {Py.Repr(Sorted(left))}, expected the seeded records");

        foreach (var index in Indexes)
        {
            var loopCount = await PollIndexCount(ddb, looped, index.Name, Records.Count);
            var batchCount = await PollIndexCount(ddb, batched, index.Name, Records.Count);
            Ensure(
                loopCount == Records.Count,
                $"index {Py.Repr(index.Name)} on the PutItem-loop table holds {loopCount} items, expected " +
                $"{Records.Count}");
            Ensure(
                batchCount == loopCount,
                $"index {Py.Repr(index.Name)} holds {batchCount} items after BatchWriteItem and {loopCount} " +
                "after the PutItem loop; a bulk write must maintain every index the single write does");
        }
    }

    /// <summary>Every item as {(ContentId, TaskId): item}, paginated and strongly consistent.</summary>
    private static async Task<Dictionary<(string, string), Dictionary<string, AttributeValue>>> ReadAll(IAmazonDynamoDB ddb, string table) =>
        (await ScanAll(ddb, table)).Items.ToDictionary(i => (i["ContentId"].S, i["TaskId"].S));

    private static bool Same(
        Dictionary<(string, string), Dictionary<string, AttributeValue>> a,
        Dictionary<(string, string), Dictionary<string, AttributeValue>> b) =>
        a.Count == b.Count && a.All(e => b.TryGetValue(e.Key, out var other) && Py.Equal(e.Value, other));

    /// <summary><c>sorted(d)</c>: the dict's keys, sorted.</summary>
    private static List<string[]> Sorted(Dictionary<(string, string), Dictionary<string, AttributeValue>> d) =>
        [.. d.Keys.Order().Select(k => new[] { k.Item1, k.Item2 })];
}
