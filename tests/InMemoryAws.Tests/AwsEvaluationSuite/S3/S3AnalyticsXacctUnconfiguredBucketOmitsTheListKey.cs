// Translated from behavioral/s3/check_s3_analytics_xacct_unconfigured_bucket_omits_the_list_key.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-analytics-xacct-unconfigured-bucket-omits-the-list-key</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3AnalyticsXacctUnconfiguredBucketOmitsTheListKey
{
    /// <summary>
    /// A bucket with no analytics configuration OMITS AnalyticsConfigurationList rather than return it empty.
    /// Real AWS answers IsTruncated=False with no list member at all, breaking a reader that indexes
    /// the list without a default; the control is the same bucket carrying the member after one write.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-analytics-xacct-unconfigured-bucket-omits-the-list-key")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-ana-");

        var body = S3Fidelity.Boto(await S3Fidelity.ListAnalyticsPage(s3, bucket));
        Ensure(
            Py.Equal(body, new Dictionary<string, object?> { ["IsTruncated"] = false }),
            "an unconfigured bucket must answer with IsTruncated=False and NO AnalyticsConfigurationList " +
            $"member, not an empty one; the body is {Py.Repr(body)}");

        await S3Fidelity.PutAnalytics(s3, bucket, S3Fidelity.AnalyticsWithoutExport("One"));
        var after = await S3Fidelity.ListAnalyticsPage(s3, bucket);
        var ids = (after.AnalyticsConfigurationList ?? []).Select(c => c.AnalyticsId).ToList();
        Ensure(
            ids.SequenceEqual(["One"]),
            "the control: after one write the same call must carry the list member with that one entry; " +
            $"the body is {Py.Repr(S3Fidelity.Boto(after))}");
    }
}
