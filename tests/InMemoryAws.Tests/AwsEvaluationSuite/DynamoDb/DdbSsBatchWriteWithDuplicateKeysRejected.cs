// Translated from behavioral/dynamodb/check_ddb_ss_batch_write_with_duplicate_keys_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.SsEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-ss-batch-write-with-duplicate-keys-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbSsBatchWriteWithDuplicateKeysRejected
{
    private const string Check = "ddb-ss-batch-write-with-duplicate-keys-rejected";

    /// <summary>
    /// BatchWriteItem's duplicate-key check is scoped to the full composite key: two PutRequests
    /// for the identical hash+range pair are rejected whole and neither lands, but two PutRequests
    /// that share only the hash key or only the range key are distinct items and both land.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-ss-batch-write-with-duplicate-keys-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await Seed(ctx, Check, "dup");

        Dictionary<string, AttributeValue> WithScore(string score)
        {
            var item = ItemOf(Rows[0]);
            item["score"] = N(score);
            return item;
        }

        var (code, message) = await Error(() => ddb.BatchWriteItemAsync(new BatchWriteItemRequest
        {
            RequestItems = new(StringComparer.Ordinal) { [name] = Puts([WithScore("1"), WithScore("2")]) },
        }));
        Ensure(code == "ValidationException", $"the request raised {Py.Repr(code)} ({Py.Repr(message)}), expected 'ValidationException'");
        Ensure(
            message == "Provided list of item keys contains duplicates",
            $"expected the duplicate-keys refusal message, got {Py.Repr(message)}");
        var key = Item(("id", S("user-001")), ("timestamp", N("1700000000")));
        var held = (await ddb.GetItemAsync(new GetItemRequest { TableName = name, Key = key, ConsistentRead = true })).Item["score"];
        Ensure(
            Py.Equal(held, N(Rows[0].Score)),
            $"user-001's score is {Py.Repr(held)} after the rejected batch, expected the seeded {Py.Repr(Rows[0].Score)}");

        async Task<AttributeValue> ScoreOf(Dictionary<string, AttributeValue> item) =>
            (await ddb.GetItemAsync(new GetItemRequest
            {
                TableName = name,
                Key = Item(("id", item["id"]), ("timestamp", item["timestamp"])),
                ConsistentRead = true,
            })).Item["score"];

        // Same hash key, different range key: not a duplicate -- the check is on the full composite
        // key, not the partition key alone -- so both land.
        var sharedHashA = Item(("id", S("user-001")), ("timestamp", N("9000000000")), ("score", N("11")));
        var sharedHashB = Item(("id", S("user-001")), ("timestamp", N("9000000001")), ("score", N("12")));
        var ok = await ddb.BatchWriteItemAsync(new BatchWriteItemRequest
        {
            RequestItems = new(StringComparer.Ordinal) { [name] = Puts([sharedHashA, sharedHashB]) },
        });
        Ensure(ok.UnprocessedItems is not { Count: > 0 }, $"the shared-hash batch left {Py.Repr(ok.UnprocessedItems)}");
        var gotA = await ScoreOf(sharedHashA);
        Ensure(Py.Equal(gotA, N("11")), $"the shared-hash batch's first item scored {Py.Repr(gotA)}, expected 11");
        var gotB = await ScoreOf(sharedHashB);
        Ensure(Py.Equal(gotB, N("12")), $"the shared-hash batch's second item scored {Py.Repr(gotB)}, expected 12");

        // Same range key, different hash key: likewise not a duplicate, so both land.
        var sharedRangeA = Item(("id", S("user-101")), ("timestamp", N("9100000000")), ("score", N("21")));
        var sharedRangeB = Item(("id", S("user-102")), ("timestamp", N("9100000000")), ("score", N("22")));
        var ok2 = await ddb.BatchWriteItemAsync(new BatchWriteItemRequest
        {
            RequestItems = new(StringComparer.Ordinal) { [name] = Puts([sharedRangeA, sharedRangeB]) },
        });
        Ensure(ok2.UnprocessedItems is not { Count: > 0 }, $"the shared-range batch left {Py.Repr(ok2.UnprocessedItems)}");
        var gotC = await ScoreOf(sharedRangeA);
        Ensure(Py.Equal(gotC, N("21")), $"the shared-range batch's first item scored {Py.Repr(gotC)}, expected 21");
        var gotD = await ScoreOf(sharedRangeB);
        Ensure(Py.Equal(gotD, N("22")), $"the shared-range batch's second item scored {Py.Repr(gotD)}, expected 22");

        // The rejected batch left no trace and the two accepted batches both landed: the positive control.
        var control = await ddb.ScanAsync(new ScanRequest { TableName = name, Select = Select.COUNT, ConsistentRead = true });
        var expected = Rows.Count + 4;
        Ensure(control.Count == expected, $"the positive control counted {control.Count}, expected {expected}");
    }
}
