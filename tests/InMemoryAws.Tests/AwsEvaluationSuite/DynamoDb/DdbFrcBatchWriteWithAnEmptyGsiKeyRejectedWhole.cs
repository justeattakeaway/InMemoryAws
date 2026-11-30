// Translated from behavioral/dynamodb/check_ddb_frc_batch_write_with_an_empty_gsi_key_rejected_whole.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.FrcEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-frc-batch-write-with-an-empty-gsi-key-rejected-whole</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbFrcBatchWriteWithAnEmptyGsiKeyRejectedWhole
{
    private const string Check = "ddb-frc-batch-write-with-an-empty-gsi-key-rejected-whole";

    /// <summary>
    /// A BatchWriteItem with empty-string GSI keys fails whole with ValidationException and the exact
    /// message, writing not even the valid item; a batch of only the valid item then succeeds.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-frc-batch-write-with-an-empty-gsi-key-rejected-whole")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await MakeTable(ctx, Check, "gsib", gsiOnTag: true);
        var (code, message) = await Error(() => ddb.BatchWriteItemAsync(new BatchWriteItemRequest
        {
            RequestItems = new(StringComparer.Ordinal) { [name] = Puts(SeedItems()) },
        }));
        Ensure(
            code == "ValidationException",
            $"the seed batch against an index on tag was refused {Py.Repr(code)} ({Py.Repr(message)}), expected " +
            "ValidationException");
        const string expected =
            "One or more parameter values are not valid. A value specified for a secondary index key " +
            "is not supported. The AttributeValue for a key attribute cannot contain an empty string " +
            "value. IndexName: by-tag, IndexKey: tag";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");
        var held = Ids((await Scan(ddb, name)).Items);
        Ensure(held.Count == 0, $"the rejected batch left {TupleRepr(held)} in the table; none of it may be written");
        var ok = await ddb.BatchWriteItemAsync(new BatchWriteItemRequest
        {
            RequestItems = new(StringComparer.Ordinal) { [name] = Puts([SeedItems()[2]]) },
        });
        Ensure(ok.UnprocessedItems is not { Count: > 0 }, $"the control batch left {Py.Repr(ok.UnprocessedItems)} unprocessed");
        held = Ids((await Scan(ddb, name)).Items);
        Ensure(held.SequenceEqual(["item3"]), $"after the control batch the table holds {TupleRepr(held)}, expected ('item3',)");
    }
}
