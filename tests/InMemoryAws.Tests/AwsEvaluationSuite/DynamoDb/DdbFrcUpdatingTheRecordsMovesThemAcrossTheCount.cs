// Translated from behavioral/dynamodb/check_ddb_frc_updating_the_records_moves_them_across_the_count.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.FrcEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-frc-updating-the-records-moves-them-across-the-count</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbFrcUpdatingTheRecordsMovesThemAcrossTheCount
{
    private const string Check = "ddb-frc-updating-the-records-moves-them-across-the-count";

    /// <summary>
    /// SET on item3 raises the filtered count to 3; REMOVE tag on item1 drops it back to 2.
    /// The count is live: SET tag = '' joins the predicate; a removed tag is not equal to ''.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-frc-updating-the-records-moves-them-across-the-count")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await MakeTable(ctx, Check, "upd");
        await Seed(ctx, name);
        async Task<int> CountMatching() => (await ScanFiltered(ddb, name, r => r.Select = Select.COUNT)).Count;

        var before = await CountMatching();
        Ensure(before == 2, $"the seeded count is {before}, expected 2");
        var got = (await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = name,
            Key = Item(("id", S("item3"))),
            UpdateExpression = "SET tag = :e, ResolvedAt = :t",
            ExpressionAttributeValues = Item((":e", S("")), (":t", N("1700000000"))),
            ReturnValues = ReturnValue.ALL_NEW,
        })).Attributes;
        Ensure(
            Py.Equal(got, Item(("id", S("item3")), ("tag", S("")), ("ResolvedAt", N("1700000000")))),
            $"UpdateItem ALL_NEW returned {Py.Repr(got)}");
        var mid = await CountMatching();
        Ensure(mid == 3, $"after setting item3's tag to '' and ResolvedAt positive the count is {mid}, expected 3");
        await ddb.UpdateItemAsync(new UpdateItemRequest { TableName = name, Key = Item(("id", S("item1"))), UpdateExpression = "REMOVE tag" });
        var after = await CountMatching();
        Ensure(after == 2, $"after removing item1's tag the count is {after}, expected 2");
        var ids = Ids((await ScanFiltered(ddb, name)).Items);
        Ensure(ids.SequenceEqual(["item2", "item3"]), $"the matching ids are {TupleRepr(ids)}, expected ('item2', 'item3')");
    }
}
