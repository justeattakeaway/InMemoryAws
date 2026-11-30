// Translated from behavioral/s3/check_s3_analytics_xacct_bucket_account_id_is_stored_without_validation.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-analytics-xacct-bucket-account-id-is-stored-without-validation</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3AnalyticsXacctBucketAccountIdIsStoredWithoutValidation
{
    /// <summary>
    /// PutBucketAnalyticsConfiguration treats BucketAccountId as an opaque string, not a validated id.
    /// A short numeric value, a non-numeric value and a dashed value are all accepted and read back
    /// exactly as written, never rejected or normalised.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-analytics-xacct-bucket-account-id-is-stored-without-validation")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-ana-");
        var dest = S3Fidelity.AnalyticsDestinationArn("val");
        var values = new Dictionary<string, object?> { ["Short"] = "123", ["Letters"] = "abcdefghijkl", ["Dashed"] = "1111-2222-3333" };
        foreach (var (cfgId, account) in values)
        {
            await S3Fidelity.PutAnalytics(s3, bucket, S3Fidelity.AnalyticsExport(cfgId, dest, account: (string)account!));
        }

        var got = (await S3Fidelity.AnalyticsById(s3, bucket))
            .ToDictionary(c => c.Key, c => S3Fidelity.AnalyticsDestinationOf(c.Value).GetValueOrDefault("BucketAccountId"), StringComparer.Ordinal);
        Ensure(
            Py.Equal(got, values),
            "every BucketAccountId must be accepted and read back exactly as written — the member is an " +
            $"opaque string to S3; wrote {Py.Repr(values)}, read {Py.Repr(got)}");
    }
}
