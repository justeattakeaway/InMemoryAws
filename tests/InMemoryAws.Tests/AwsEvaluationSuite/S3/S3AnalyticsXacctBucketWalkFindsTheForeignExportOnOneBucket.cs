// Translated from behavioral/s3/check_s3_analytics_xacct_bucket_walk_finds_the_foreign_export_on_one_bucket.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-analytics-xacct-bucket-walk-finds-the-foreign-export-on-one-bucket</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3AnalyticsXacctBucketWalkFindsTheForeignExportOnOneBucket
{
    /// <summary>The foreign account the export declares.</summary>
    private static readonly string Foreign = new('1', 12);

    /// <summary>
    /// Walking ListBuckets and each bucket's analytics list finds the foreign export on exactly one bucket.
    /// State must be keyed per bucket: of three buckets holding a foreign export, an owner-named export
    /// and no export at all, the walk must find the foreign one only where it lives.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-analytics-xacct-bucket-walk-finds-the-foreign-export-on-one-bucket")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var owner = ctx.Account;
        var token = FidelityContext.UniqueName("sim2real-scn-anaw-");
        var buckets = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var role in new[] { "xacct", "owner", "bare" })
        {
            buckets[role] = await S3Fidelity.CreateNamedBucket(ctx, $"{token}-{role}");
        }

        var dest = S3Fidelity.AnalyticsDestinationArn("walk");
        await S3Fidelity.PutAnalytics(s3, buckets["xacct"], S3Fidelity.AnalyticsExport("Shared", dest, account: Foreign));
        await S3Fidelity.PutAnalytics(s3, buckets["owner"], S3Fidelity.AnalyticsExport("Shared", dest, account: owner));

        // Step 1 of the walk: the account's buckets, paginated.
        var names = (await AllBucketNames(s3)).Where(n => n.StartsWith(token + "-", StringComparison.Ordinal)).Order(StringComparer.Ordinal).ToList();
        var expectedNames = buckets.Values.Order(StringComparer.Ordinal).ToList();
        Ensure(
            names.SequenceEqual(expectedNames),
            $"ListBuckets must enumerate the three buckets this check created; under {Py.Repr(token)} it lists {Py.Repr(names)}");

        // Step 2: each bucket's configurations through the predicate.
        var found = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var name in names)
        {
            found[name] = S3Fidelity.CrossAccount(await S3Fidelity.AnalyticsConfigs(s3, name), owner);
        }

        var hits = found.Where(f => ((System.Collections.IList)f.Value!).Count > 0).ToDictionary(f => f.Key, f => f.Value, StringComparer.Ordinal);
        Ensure(
            Py.Equal(hits, new Dictionary<string, object?> { [buckets["xacct"]] = new List<(string, string)> { ("Shared", Foreign) } }),
            "the walk must find the foreign export on exactly the one bucket that holds it — the SAME Id " +
            "on the owner-account bucket must not match, and the bare bucket has nothing; per bucket it " +
            $"found {Py.Repr(found)}");
    }

    /// <summary><c>_all_bucket_names(s3)</c>: every bucket in the account, following ContinuationToken.</summary>
    private static async Task<List<string>> AllBucketNames(IAmazonS3 s3)
    {
        var names = new List<string>();
        string? token = null;
        while (true)
        {
            var page = await s3.ListBucketsAsync(new ListBucketsRequest { ContinuationToken = token });
            names.AddRange((page.Buckets ?? []).Select(b => b.BucketName));
            token = page.ContinuationToken;
            if (string.IsNullOrEmpty(token))
            {
                return names;
            }
        }
    }
}
