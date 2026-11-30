// Translated from behavioral/dynamodb/check_ddb_wf_transact_write_items_seeds_the_same_estate_as_batch_write.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.WfEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-wf-transact-write-items-seeds-the-same-estate-as-batch-write</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbWfTransactWriteItemsSeedsTheSameEstateAsBatchWrite
{
    private const string Check = "ddb-wf-transact-write-items-seeds-the-same-estate-as-batch-write";

    /// <summary>
    /// TransactWriteItems and BatchWriteItem leave two tables holding the identical seeded state.
    /// A transactional write has its own item-collection path; it must converge on the same items,
    /// compared item by item, as a batched write of the identical rows.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-wf-transact-write-items-seeds-the-same-estate-as-batch-write")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var batched = await MakeTable(ctx, Check, "sim2real-ddbwf-txb-");
        var transacted = await MakeTable(ctx, Check, "sim2real-ddbwf-txt-");

        await ddb.BatchWriteItemAsync(new BatchWriteItemRequest
        {
            RequestItems = new(StringComparer.Ordinal) { [batched] = Puts(Rows.Select(ItemOf)) },
        });
        var resp = await ddb.TransactWriteItemsAsync(new TransactWriteItemsRequest
        {
            TransactItems = [.. Rows.Select(r => new TransactWriteItem { Put = new Put { TableName = transacted, Item = ItemOf(r) } })],
        });
        Ensure(
            resp.ConsumedCapacity is null,
            $"TransactWriteItems reported ConsumedCapacity {Py.Repr(resp.ConsumedCapacity?.Select(c => c.TableName).ToList())} without " +
            "ReturnConsumedCapacity being requested");

        var left = await ReadAll(ddb, batched);
        var right = await ReadAll(ddb, transacted);
        Ensure(left.Count == Rows.Count, $"the BatchWriteItem table holds {left.Count} items, expected {Rows.Count}");
        Ensure(
            SameState(right, left),
            $"the TransactWriteItems table holds {StateRepr(right)} while BatchWriteItem produced {StateRepr(left)}; two " +
            "write routes to the same declared state must be indistinguishable afterwards");
        var want = Declared();
        Ensure(SameState(right, want), $"the transacted state is {StateRepr(right)}, expected {StateRepr(want)}");
    }
}
