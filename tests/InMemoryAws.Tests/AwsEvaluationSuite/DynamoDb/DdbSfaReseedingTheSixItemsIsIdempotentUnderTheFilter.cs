// Translated from behavioral/dynamodb/check_ddb_sfa_reseeding_the_six_items_is_idempotent_under_the_filter.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.SfaEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-sfa-reseeding-the-six-items-is-idempotent-under-the-filter</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbSfaReseedingTheSixItemsIsIdempotentUnderTheFilter
{
    private const string Check = "ddb-sfa-reseeding-the-six-items-is-idempotent-under-the-filter";

    /// <summary>
    /// Re-running the same BatchWriteItem seed twice leaves the six items byte-identical and the attribute_exists answer unchanged.
    /// A PutRequest replaces by key, so an emulator that appends, or merges attributes across writes,
    /// drifts the answer on a second seeding.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-sfa-reseeding-the-six-items-is-idempotent-under-the-filter")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await MakeTable(ctx, Check, "reseed");
        await Seed(ctx, name);
        var first = await Scan(ddb, name);
        await Seed(ctx, name);
        var second = await Scan(ddb, name);

        var byId = SeedItems().ToDictionary(i => i["id"].S, StringComparer.Ordinal);
        foreach (var (label, snap) in new[] { ("first", first), ("second", second) })
        {
            Ensure(
                Ids(snap.Items).SequenceEqual(All),
                $"after the {label} seeding the table holds {TupleRepr(Ids(snap.Items))}, expected {TupleRepr(All)}");
            List<string> differ = [.. snap.Items.Where(i => !Py.Equal(i, byId[i["id"].S])).Select(i => i["id"].S)];
            Ensure(differ.Count == 0, $"after the {label} seeding items {Py.Repr(differ)} differ from the seed");
        }

        var have = Ids((await ScanExists(ddb, name)).Items);
        Ensure(have.SequenceEqual(With), $"after re-seeding attribute_exists returned {TupleRepr(have)}, expected {TupleRepr(With)}");
    }
}
