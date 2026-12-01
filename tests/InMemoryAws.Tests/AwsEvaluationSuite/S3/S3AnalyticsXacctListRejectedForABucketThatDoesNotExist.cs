// Translated from behavioral/s3/check_s3_analytics_xacct_list_rejected_for_a_bucket_that_does_not_exist.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-analytics-xacct-list-rejected-for-a-bucket-that-does-not-exist</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3AnalyticsXacctListRejectedForABucketThatDoesNotExist
{
    /// <summary>The exact message real AWS returns with this refusal.</summary>
    private const string NoSuchBucketMessage = "The specified bucket does not exist";

    /// <summary>The foreign account the export declares.</summary>
    private static readonly string Foreign = new('1', 12);

    /// <summary>
    /// ListBucketAnalyticsConfigurations on a bucket that does not exist is NoSuchBucket with
    /// S3's exact message, not an empty list; the same call on an existing bucket lists its
    /// configuration.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-analytics-xacct-list-rejected-for-a-bucket-that-does-not-exist")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-ana-");
        await S3Fidelity.PutAnalytics(s3, bucket, S3Fidelity.AnalyticsExport("Present", S3Fidelity.AnalyticsDestinationArn("nob"), account: Foreign));
        var missing = FidelityContext.UniqueName("sim2real-scn-ana-never-");

        var error = await S3Fidelity.Error(
            () => S3Fidelity.ListAnalyticsPage(s3, missing),
            "the call succeeded; real AWS rejects it, so there is no error to read");
        Ensure(
            error.Code == "NoSuchBucket",
            $"listing analytics configurations on a bucket that was never created must be rejected NoSuchBucket; got {Py.Repr(error.Code)}");
        Ensure(
            error.Message == NoSuchBucketMessage,
            $"the NoSuchBucket refusal must carry the exact message {Py.Repr(NoSuchBucketMessage)}; got {Py.Repr(error.Message)}");

        // Positive control: the bucket that exists lists its configuration.
        var ids = await S3Fidelity.AnalyticsIds(s3, bucket);
        Ensure(ids.SequenceEqual(["Present"]), $"the control list on an existing bucket must return its configuration; got {Py.Repr(ids)}");
    }
}
