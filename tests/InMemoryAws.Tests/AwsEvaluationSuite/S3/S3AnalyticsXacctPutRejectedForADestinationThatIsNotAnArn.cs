// Translated from behavioral/s3/check_s3_analytics_xacct_put_rejected_for_a_destination_that_is_not_an_arn.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-analytics-xacct-put-rejected-for-a-destination-that-is-not-an-arn</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3AnalyticsXacctPutRejectedForADestinationThatIsNotAnArn
{
    /// <summary>The foreign account the export declares.</summary>
    private static readonly string Foreign = new('1', 12);

    /// <summary>
    /// A destination Bucket given as a bare name, not an ARN, is InvalidDestination with an exact
    /// message, but only once the Id has already passed its own, earlier validation.
    /// S3BucketDestination.Bucket is an ARN, parsed at write time without ever resolving it.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-analytics-xacct-put-rejected-for-a-destination-that-is-not-an-arn")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-ana-");
        var dest = S3Fidelity.AnalyticsDestinationArn("arn");
        var bareName = dest.Split(":::", 2)[1];

        var error = await S3Fidelity.Error(
            () => S3Fidelity.PutAnalytics(s3, bucket, S3Fidelity.AnalyticsExport("BareName", bareName, account: Foreign)),
            "the call SUCCEEDED where real AWS rejects it");
        Ensure(
            (error.Code, error.Message) == ("InvalidDestination", "Invalid bucket ARN."),
            "a destination Bucket that is a bare name, not an ARN, must be rejected InvalidDestination " +
            $"'Invalid bucket ARN.'; got {Py.Repr((error.Code, error.Message))}");
        var ids = await S3Fidelity.AnalyticsIds(s3, bucket);
        Ensure(ids.Count == 0, $"the rejected write must store nothing; the bucket lists {Py.Repr(ids)}");

        // The same bad destination, now paired with an Id outside the allowed pattern too: the Id check
        // runs first, so a template that gets both fields wrong is told about the Id, not the ARN.
        error = await S3Fidelity.Error(
            () => S3Fidelity.PutAnalytics(s3, bucket, S3Fidelity.AnalyticsExport("bad id/x", bareName, account: Foreign)),
            "the call SUCCEEDED where real AWS rejects it");
        Ensure(
            (error.Code, error.Message) == ("InvalidConfigId", @"Config Id does not match the pattern ^[a-zA-Z0-9\-_.]+$"),
            "an Id outside the allowed pattern must be rejected InvalidConfigId before the destination " +
            $"is ever parsed, even though the destination is bad too; got {Py.Repr((error.Code, error.Message))}");
        ids = await S3Fidelity.AnalyticsIds(s3, bucket);
        Ensure(ids.Count == 0, $"the rejected write must store nothing; the bucket lists {Py.Repr(ids)}");

        // Positive control: the same bucket name as an ARN, with a valid Id, is accepted.
        await S3Fidelity.PutAnalytics(s3, bucket, S3Fidelity.AnalyticsExport("Arn", dest, account: Foreign));
        ids = await S3Fidelity.AnalyticsIds(s3, bucket);
        Ensure(ids.SequenceEqual(["Arn"]), $"the control write with an ARN destination must be listed; got {Py.Repr(ids)}");
    }
}
