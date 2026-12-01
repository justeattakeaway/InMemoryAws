// Translated from behavioral/dynamodb/check_ddb_ss_batch_get_item_resolves_a_respelled_numeric_sort_key.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.SsEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-ss-batch-get-item-resolves-a-respelled-numeric-sort-key</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbSsBatchGetItemResolvesARespelledNumericSortKey
{
    private const string Check = "ddb-ss-batch-get-item-resolves-a-respelled-numeric-sort-key";

    /// <summary>
    /// BatchGetItem resolves every seeded record in one call off its N-typed sort key, canonicalising
    /// a key respelled with a trailing '.0' to the same record its exact spelling returns.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-ss-batch-get-item-resolves-a-respelled-numeric-sort-key")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await Seed(ctx, Check, "rt", waiterDelaySeconds: 1, waiterMaxAttempts: 60);
        var keys = Rows.Select(KeyOf).ToList();
        var (respelledId, canonicalStamp) = (Rows[2].Id, Rows[2].Timestamp);
        keys[2] = Item(("id", S(respelledId)), ("timestamp", N($"{canonicalStamp}.0")));
        var resp = await ddb.BatchGetItemAsync(new BatchGetItemRequest
        {
            RequestItems = new(StringComparer.Ordinal) { [name] = new KeysAndAttributes { Keys = keys, ConsistentRead = true } },
        });
        Ensure(
            resp.UnprocessedKeys is not { Count: > 0 },
            $"BatchGetItem left {Py.Repr(resp.UnprocessedKeys)} unprocessed for a 5-key request, " +
            "well under the 100-key cap");
        var got = resp.Responses[name].ToDictionary(i => i["id"].S, i => i["timestamp"], StringComparer.Ordinal);
        var want = Rows.ToDictionary(r => r.Id, r => N(r.Timestamp), StringComparer.Ordinal);
        Ensure(
            Py.Equal(got, want),
            $"BatchGetItem returned sort keys {Py.Repr(got)}, expected {Py.Repr(want)} -- the key respelled " +
            $"'{canonicalStamp}.0' must resolve to the same canonical N value as every other row");
    }
}
