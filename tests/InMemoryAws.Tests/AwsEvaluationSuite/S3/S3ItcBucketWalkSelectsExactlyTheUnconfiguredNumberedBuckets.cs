// Translated from behavioral/s3/check_s3_itc_bucket_walk_selects_exactly_the_unconfigured_numbered_buckets.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using System.Text.RegularExpressions;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-itc-bucket-walk-selects-exactly-the-unconfigured-numbered-buckets</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3ItcBucketWalkSelectsExactlyTheUnconfiguredNumberedBuckets
{
    /// <summary>
    /// Of three numbered buckets, a ListBuckets walk plus each bucket's Intelligent-Tiering list names
    /// exactly the two unconfigured ones; a configuration leaking to a sibling bucket names a different set.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-itc-bucket-walk-selects-exactly-the-unconfigured-numbered-buckets")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var baseName = FidelityContext.UniqueName("sim2real-scn-itc-walk-");
        var made = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var suffix in new[] { "bucket1", "bucket2", "bucket3", "bucketlogs" })
        {
            made[suffix] = await S3Fidelity.CreateNamedBucket(ctx, $"{baseName}-{suffix}");
        }

        await S3Fidelity.PutTiering(s3, made["bucket1"], S3Fidelity.Tiering(
            "MyIntelligentTieringConfig",
            "Enabled",
            S3Fidelity.TieringAndFilter("documents/", ("department", "finance")),
            (90, "ARCHIVE_ACCESS"),
            (180, "DEEP_ARCHIVE_ACCESS")));

        // ListBuckets can lag a fresh create; poll until all four are visible, then narrow.
        var names = await S3Fidelity.Poll(ctx, () => S3CoreFidelity.ListBucketNames(s3, baseName + "-"), got => got.Count >= 4);
        Ensure(
            names.Count >= 4,
            $"ListBuckets shows the four buckets under {Py.Repr(baseName)} not met within 60.0s. Last result: {Py.Repr(names)}");
        Ensure(
            names.Order(StringComparer.Ordinal).SequenceEqual(made.Values.Order(StringComparer.Ordinal)),
            $"the enumeration must find exactly the four buckets; got {Py.Repr(names)}");
        var numbered = new Regex("^" + Regex.Escape(baseName) + "-bucket[0-9]", RegexOptions.CultureInvariant);
        var candidates = names.Where(n => numbered.IsMatch(n)).Order(StringComparer.Ordinal).ToList();
        Ensure(
            candidates.SequenceEqual([made["bucket1"], made["bucket2"], made["bucket3"]]),
            $"the numbered filter must keep bucket1..3 and drop bucketlogs; kept {Py.Repr(candidates)}");
        var missing = new List<string>();
        foreach (var candidate in candidates)
        {
            if ((await S3Fidelity.ListTieringPage(s3, candidate)).IntelligentTieringConfigurationList is null)
            {
                missing.Add(candidate);
            }
        }

        Ensure(
            missing.SequenceEqual([made["bucket2"], made["bucket3"]]),
            $"exactly bucket2 and bucket3 have no configuration; the walk named {Py.Repr(missing)}");
        var logsPage = S3Fidelity.Boto(await S3Fidelity.ListTieringPage(s3, made["bucketlogs"]));
        Ensure(
            Py.Equal(logsPage, S3Fidelity.Dict(("IsTruncated", false))),
            $"the excluded sibling is unconfigured too, so its exclusion is the name filter's doing; got {Py.Repr(logsPage)}");
    }
}
