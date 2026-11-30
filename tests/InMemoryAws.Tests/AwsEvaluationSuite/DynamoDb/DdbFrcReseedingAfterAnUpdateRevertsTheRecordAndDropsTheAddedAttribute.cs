// Translated from behavioral/dynamodb/check_ddb_frc_reseeding_after_an_update_reverts_the_record_and_drops_the_added_attribute.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.FrcEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-frc-reseeding-after-an-update-reverts-the-record-and-drops-the-added-attribute</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbFrcReseedingAfterAnUpdateRevertsTheRecordAndDropsTheAddedAttribute
{
    private const string Check = "ddb-frc-reseeding-after-an-update-reverts-the-record-and-drops-the-added-attribute";

    /// <summary>
    /// Re-running the BatchWriteItem seed after an UpdateItem reverts that record whole: the attribute the update added is gone and the count returns to 2.
    /// A PutRequest replaces the stored item rather than merging into it, so a re-seed resets drifted records.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-frc-reseeding-after-an-update-reverts-the-record-and-drops-the-added-attribute")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await MakeTable(ctx, Check, "revert");
        await Seed(ctx, name);
        var record = SeedItems()[2];
        var key = Item(("id", record["id"]));

        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = name,
            Key = key,
            UpdateExpression = "SET tag = :e, ResolvedAt = :t, #n = :n",
            ExpressionAttributeNames = Names(("#n", "note")),
            ExpressionAttributeValues = Item((":e", S("")), (":t", N("7")), (":n", S("reopened"))),
        });
        var drifted = (await ddb.GetItemAsync(new GetItemRequest { TableName = name, Key = key, ConsistentRead = true })).Item;
        var wantDrift = Item(("id", record["id"]), ("tag", S("")), ("ResolvedAt", N("7")), ("note", S("reopened")));
        Ensure(Py.Equal(drifted, wantDrift), $"the update left {Py.Repr(drifted)}, expected {Py.Repr(wantDrift)}");
        var joined = await ScanFiltered(ddb, name, r => r.Select = Select.COUNT);
        Ensure(
            joined.Count == Match.Count + 1,
            $"with the updated record the filter counts {joined.Count}, expected {Match.Count + 1}");

        await Seed(ctx, name);
        var reverted = (await ddb.GetItemAsync(new GetItemRequest { TableName = name, Key = key, ConsistentRead = true })).Item;
        Ensure(
            Py.Equal(reverted, record),
            $"after re-seeding the record reads {Py.Repr(reverted)}, expected exactly the seed {Py.Repr(record)}; a " +
            "merge would keep 'note'");
        var res = await ScanFiltered(ddb, name);
        var seedCount = SeedItems().Length;
        Ensure(
            Ids(res.Items).SequenceEqual(Match) && res.Scanned == seedCount,
            $"after re-seeding the filter returns {TupleRepr(Ids(res.Items))} of {res.Scanned} examined, " +
            $"expected {TupleRepr(Match)} of {seedCount}");
        var stored = (await Scan(ddb, name)).Items.OrderBy(i => i["id"].S, StringComparer.Ordinal).ToList();
        var seed = SeedItems().OrderBy(i => i["id"].S, StringComparer.Ordinal).ToList();
        Ensure(Py.Equal(stored, seed), $"after re-seeding the table holds {Py.Repr(stored)}, expected the seed items unchanged");
    }
}
