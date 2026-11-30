// Translated from behavioral/dynamodb/check_ddb_wf_reset_and_reseed_converges_to_the_same_state.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.WfEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-wf-reset-and-reseed-converges-to-the-same-state</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbWfResetAndReseedConvergesToTheSameState
{
    private const string Check = "ddb-wf-reset-and-reseed-converges-to-the-same-state";

    /// <summary>
    /// Seeding, clearing and re-seeding a table is idempotent: every pass lands on the same state.
    /// Deletes must leave no item a later scan returns, and a Put on an existing key overwrites.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-wf-reset-and-reseed-converges-to-the-same-state")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await MakeTable(ctx, Check, "sim2real-ddbwf-reset-");

        async Task<Dictionary<(string Id, string Timestamp), (string WorkflowId, string Status)>> SeedThenRead()
        {
            await ddb.BatchWriteItemAsync(new BatchWriteItemRequest
            {
                RequestItems = new(StringComparer.Ordinal) { [name] = Puts(Rows.Select(ItemOf)) },
            });
            return await ReadAll(ddb, name);
        }

        async Task<Dictionary<(string Id, string Timestamp), (string WorkflowId, string Status)>> ClearThenRead()
        {
            foreach (var key in (await ReadAll(ddb, name)).Keys)
            {
                await ddb.DeleteItemAsync(new DeleteItemRequest { TableName = name, Key = Item(("id", S(key.Id)), ("timestamp", S(key.Timestamp))) });
            }

            return await ReadAll(ddb, name);
        }

        var first = await SeedThenRead();
        Ensure(
            first.Count == Rows.Count,
            $"the first seeding produced {first.Count} items, expected {Rows.Count}: {StateRepr(first)}");

        // Re-seed WITHOUT clearing: a Put on an existing key must overwrite, never append.
        var again = await SeedThenRead();
        Ensure(
            SameState(again, first),
            $"re-seeding the same keys produced {StateRepr(again)}, not the original {StateRepr(first)} -- a repeated " +
            "Put must overwrite, and an estate that doubled would change every count derived from it");

        var cleared = await ClearThenRead();
        Ensure(
            cleared.Count == 0,
            $"clearing the table left {StateRepr(cleared)}; a scan after the deletes must return nothing, and a " +
            "delete that leaves readable tombstones lands here");

        var restored = await SeedThenRead();
        Ensure(
            SameState(restored, first),
            $"the reset converged to {StateRepr(restored)}, not the pre-clear state {StateRepr(first)}");
        var want = Declared();
        Ensure(SameState(restored, want), $"the converged state is {StateRepr(restored)}, expected {StateRepr(want)}");
    }
}
