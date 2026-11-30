// Translated from behavioral/s3/check_s3_analytics_xacct_foreign_regional_endpoint_reads_the_same_list.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-analytics-xacct-foreign-regional-endpoint-reads-the-same-list</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3AnalyticsXacctForeignRegionalEndpointReadsTheSameList
{
    /// <summary>The foreign account the export declares.</summary>
    private static readonly string Foreign = new('1', 12);

    /// <summary>
    /// A client configured for ANOTHER region lists the bucket's analytics configurations identically.
    /// A bucket sub-resource resolves through a foreign regional endpoint, so a client pinned to a
    /// different region than the bucket still lists and gets the same documents as one in its own region.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-analytics-xacct-foreign-regional-endpoint-reads-the-same-list")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var owner = ctx.Account;
        // Derived, never hardcoded: a literal us-east-1 would make this vacuous on a us-east-1 lease.
        var foreign = ctx.Region == "us-east-1" ? "us-west-2" : "us-east-1";
        Ensure(foreign != ctx.Region, $"the foreign region must differ from {Py.Repr(ctx.Region)}");

        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-ana-rgn-");
        var dest = S3Fidelity.AnalyticsDestinationArn("rgn");
        foreach (var cfg in new[] { S3Fidelity.AnalyticsExport("Foreign", dest, account: Foreign), S3Fidelity.AnalyticsExport("Owner", dest, account: owner) })
        {
            await S3Fidelity.PutAnalytics(s3, bucket, cfg);
        }

        var home = await S3Fidelity.AnalyticsConfigs(s3, bucket);
        var homeDocs = home.Select(S3Fidelity.Boto).ToList();
        Ensure(
            home.Select(c => c.AnalyticsId).Order(StringComparer.Ordinal).SequenceEqual(["Foreign", "Owner"]),
            $"the home-region list must resolve both writes before the foreign read can be compared; got {Py.Repr(homeDocs)}");

        var other = ctx.S3Client(foreign);
        var away = await S3Fidelity.AnalyticsConfigs(other, bucket);
        var awayDocs = away.Select(S3Fidelity.Boto).ToList();
        Ensure(
            Py.Equal(awayDocs, homeDocs),
            $"the list read through {Py.Repr(foreign)} must be the same documents as through {Py.Repr(ctx.Region)}; " +
            $"foreign {Py.Repr(awayDocs)}, home {Py.Repr(homeDocs)}");
        Ensure(
            S3Fidelity.CrossAccount(away, owner).SequenceEqual([("Foreign", Foreign)]),
            $"the task's answer computed from the foreign-region read must still be the foreign arm; got {Py.Repr(S3Fidelity.CrossAccount(away, owner))}");
        var located = (await other.GetBucketLocationAsync(new GetBucketLocationRequest { BucketName = bucket })).Location?.Value;
        Ensure(
            located == ctx.Region,
            $"the bucket must really be in {Py.Repr(ctx.Region)}, so the read above crossed a region; " +
            $"GetBucketLocation via {Py.Repr(foreign)} reported {Py.Repr(located)}");
    }
}
