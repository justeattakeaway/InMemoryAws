// Translated from behavioral/s3/check_s3_analytics_xacct_get_rejected_for_an_unknown_configuration_id.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-analytics-xacct-get-rejected-for-an-unknown-configuration-id</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3AnalyticsXacctGetRejectedForAnUnknownConfigurationId
{
    /// <summary>The foreign account the export declares.</summary>
    private static readonly string Foreign = new('1', 12);

    /// <summary>
    /// GetBucketAnalyticsConfiguration on an unwritten Id is NoSuchConfiguration even when the
    /// bucket holds another configuration; the written Id still returns its document and is the
    /// only one listed.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-analytics-xacct-get-rejected-for-an-unknown-configuration-id")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-ana-");
        var sentConfiguration = S3Fidelity.AnalyticsExport("Present", S3Fidelity.AnalyticsDestinationArn("unk"), account: Foreign);
        var sent = S3Fidelity.Boto(sentConfiguration);
        await S3Fidelity.PutAnalytics(s3, bucket, sentConfiguration);

        // The .NET SDK answers GetBucketAnalyticsConfiguration's 404 as an empty success; the refusal is read off the wire.
        var error = await S3Fidelity.AnalyticsGetError(ctx, bucket, "Absent");
        Ensure(
            error.Code == "NoSuchConfiguration",
            "Get on an Id never written must be rejected NoSuchConfiguration even though the bucket holds " +
            $"another configuration; got {Py.Repr(error.Code)}");
        Ensure(
            error.Message == "The specified configuration does not exist.",
            $"NoSuchConfiguration must carry S3's own message; got {Py.Repr(error.Message)}");

        // Positive control: the Id that was written resolves to its document.
        var got = S3Fidelity.Boto(await S3Fidelity.GetAnalytics(s3, bucket, "Present"));
        Ensure(Py.Equal(got, sent), $"the control Get on the written Id must return it; sent {Py.Repr(sent)}, got {Py.Repr(got)}");
        var ids = await S3Fidelity.AnalyticsIds(s3, bucket);
        Ensure(ids.SequenceEqual(["Present"]), $"the failed Get must not have changed the bucket; it lists {Py.Repr(ids)}");
    }
}
