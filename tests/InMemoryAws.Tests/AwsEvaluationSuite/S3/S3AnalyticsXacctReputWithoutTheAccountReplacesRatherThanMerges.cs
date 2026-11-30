// Translated from behavioral/s3/check_s3_analytics_xacct_reput_without_the_account_replaces_rather_than_merges.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-analytics-xacct-reput-without-the-account-replaces-rather-than-merges</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3AnalyticsXacctReputWithoutTheAccountReplacesRatherThanMerges
{
    /// <summary>The foreign account the export declares.</summary>
    private static readonly string Foreign = new('1', 12);

    /// <summary>
    /// Re-putting a configuration by Id without BucketAccountId replaces it wholesale: one entry
    /// remains, equal to the new document, and it no longer reads as cross-account.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-analytics-xacct-reput-without-the-account-replaces-rather-than-merges")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var owner = ctx.Account;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-ana-");
        var first = S3Fidelity.AnalyticsExport("Export", S3Fidelity.AnalyticsDestinationArn("old"), account: Foreign, prefix: "old/");
        await S3Fidelity.PutAnalytics(s3, bucket, first);
        var before = S3Fidelity.CrossAccount(await S3Fidelity.AnalyticsConfigs(s3, bucket), owner);
        Ensure(
            before.SequenceEqual([("Export", Foreign)]),
            $"the first write must read as cross-account before the replace is meaningful; got {Py.Repr(before)}");

        var second = S3Fidelity.AnalyticsExport("Export", S3Fidelity.AnalyticsDestinationArn("new"));
        await S3Fidelity.PutAnalytics(s3, bucket, second);
        var listed = await S3Fidelity.AnalyticsConfigs(s3, bucket);
        Ensure(
            listed.Count == 1,
            $"a re-put of the same Id must not add a second entry; the bucket lists {Py.Repr(listed.Select(c => c.AnalyticsId).ToList())}");
        var sent = S3Fidelity.Boto(second);
        var entry = S3Fidelity.Boto(listed[0]);
        Ensure(
            Py.Equal(entry, sent),
            "the re-put document must REPLACE the old one wholesale — no BucketAccountId, no Prefix, the " +
            $"new ARN; sent {Py.Repr(sent)}, listed {Py.Repr(entry)}");
        Ensure(
            S3Fidelity.CrossAccount(listed, owner).Count == 0,
            $"after the replace the configuration must no longer be cross-account; the predicate selected {Py.Repr(S3Fidelity.CrossAccount(listed, owner))}");
    }
}
