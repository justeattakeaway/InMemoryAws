// Translated from behavioral/dynamodb/check_ddb_gsi_batch_get_item_resolves_every_composite_key.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.GsiEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-gsi-batch-get-item-resolves-every-composite-key</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbGsiBatchGetItemResolvesEveryCompositeKey
{
    private const string Check = "ddb-gsi-batch-get-item-resolves-every-composite-key";

    /// <summary>
    /// BatchGetItem over all twenty composite keys returns all twenty whole items, with nothing
    /// unprocessed and no capacity nobody asked for. A key whose partition exists but whose sort key
    /// does not is simply absent from Responses, never reported as unprocessed.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-gsi-batch-get-item-resolves-every-composite-key")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await CreateTable(ctx, Check, "sim2real-ddbgsi-bget-");
        await Seed(ctx, name);

        var keys = Records.Select(KeyOf).ToList();
        var resp = await ddb.BatchGetItemAsync(new BatchGetItemRequest
        {
            RequestItems = new(StringComparer.Ordinal) { [name] = new KeysAndAttributes { Keys = keys, ConsistentRead = true } },
        });
        Ensure(
            resp.UnprocessedKeys is not { Count: > 0 },
            $"BatchGetItem left {Py.Repr(resp.UnprocessedKeys)} unprocessed on a {keys.Count}-key request");
        Ensure(
            resp.ConsumedCapacity is null,
            $"BatchGetItem reported ConsumedCapacity {Py.Repr(resp.ConsumedCapacity)} without " +
            "ReturnConsumedCapacity being requested");
        var items = resp.Responses[name];
        Ensure(
            items.Count == Records.Count,
            $"BatchGetItem returned {items.Count} items for {keys.Count} keys with nothing unprocessed");
        var got = items.ToDictionary(i => (i["ContentId"].S, i["TaskId"].S));
        Ensure(
            got.Keys.ToHashSet().SetEquals(Records.Select(r => (r.ContentId, r.TaskId))),
            $"the resolved key set is {Py.Repr(got.Keys.Order().Select(k => new[] { k.Item1, k.Item2 }))}, expected every seeded composite key");
        foreach (var row in Records)
        {
            Ensure(
                Py.Equal(got[(row.ContentId, row.TaskId)], ItemOf(row)),
                $"the item at ({Py.Repr(row.ContentId)}, {Py.Repr(row.TaskId)}) came back as {Py.Repr(got[(row.ContentId, row.TaskId)])}, expected " +
                $"{Py.Repr(ItemOf(row))}");
        }

        // A key whose partition exists but whose sort key does not must simply be ABSENT from Responses.
        var bogus = Item(("ContentId", S(Records[0].ContentId)), ("TaskId", S("TASK999")));
        var partial = await ddb.BatchGetItemAsync(new BatchGetItemRequest
        {
            RequestItems = new(StringComparer.Ordinal) { [name] = new KeysAndAttributes { Keys = [bogus, keys[0]], ConsistentRead = true } },
        });
        var returned = partial.Responses[name].Select(i => (i["ContentId"].S, i["TaskId"].S)).ToList();
        Ensure(
            returned.SequenceEqual([(Records[0].ContentId, Records[0].TaskId)]),
            $"a batch of one real and one absent key resolved {Py.Repr(returned.Select(k => new[] { k.Item1, k.Item2 }))}, expected only the real one " +
            "-- an absent item is omitted from Responses, never reported as unprocessed");
        Ensure(
            partial.UnprocessedKeys is not { Count: > 0 },
            $"the absent key was reported as unprocessed ({Py.Repr(partial.UnprocessedKeys)}) rather than " +
            "simply missing from Responses");
    }
}
