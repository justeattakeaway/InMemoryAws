// Translated from behavioral/s3/check_s3_itc_get_per_id_matches_each_list_entry.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-itc-get-per-id-matches-each-list-entry</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3ItcGetPerIdMatchesEachListEntry
{
    /// <summary>
    /// Get by each of three differently-filtered Ids returns exactly that Id's List entry.
    /// List must report exactly the three Ids, each equal to what was stored; an implementation that keys
    /// Get on the bucket alone and returns one document fails.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-itc-get-per-id-matches-each-list-entry")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-itc-ids-");
        IntelligentTieringConfiguration[] configs =
        [
            S3Fidelity.Tiering("alpha", "Enabled", S3Fidelity.TieringPrefixFilter("a/"), (120, "ARCHIVE_ACCESS")),
            S3Fidelity.Tiering("beta", "Enabled", S3Fidelity.TieringTagFilter("tier", "cold"), (365, "DEEP_ARCHIVE_ACCESS")),
            S3Fidelity.Tiering("gamma", "Disabled", S3Fidelity.TieringAndFilter("g/", ("x", "1"), ("y", "2")), (90, "ARCHIVE_ACCESS"), (180, "DEEP_ARCHIVE_ACCESS")),
        ];
        foreach (var cfg in configs)
        {
            await S3Fidelity.PutTiering(s3, bucket, cfg);
        }

        // IntelligentTieringConfigurationList documents no order, so entries are keyed by Id.
        var entries = ((await S3Fidelity.ListTieringPage(s3, bucket)).IntelligentTieringConfigurationList ?? [])
            .Select(S3Fidelity.Boto)
            .OrderBy(e => e.GetValueOrDefault("Id") as string ?? "", StringComparer.Ordinal)
            .ToList();
        var ids = entries.Select(e => e.GetValueOrDefault("Id")).ToList();
        Ensure(
            Py.Equal(ids, new List<object?> { "alpha", "beta", "gamma" }),
            $"List must report the three stored Ids; it reports {Py.Repr(ids)}");
        foreach (var (entry, cfg) in entries.Zip(configs))
        {
            var want = S3Fidelity.Boto(cfg);
            Ensure(Py.Equal(entry, want), $"List entry {Py.Repr(entry.GetValueOrDefault("Id"))} must equal what was stored {Py.Repr(want)}; got {Py.Repr(entry)}");
            var got = S3Fidelity.Boto(await S3Fidelity.GetTiering(s3, bucket, cfg.IntelligentTieringId));
            Ensure(Py.Equal(got, entry), $"Get {Py.Repr(cfg.IntelligentTieringId)} must equal its List entry {Py.Repr(entry)}; got {Py.Repr(got)}");
        }
    }
}
