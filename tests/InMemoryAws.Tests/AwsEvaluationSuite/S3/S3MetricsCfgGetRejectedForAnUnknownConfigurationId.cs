// Translated from behavioral/s3/check_s3_metrics_cfg_get_rejected_for_an_unknown_configuration_id.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-metrics-cfg-get-rejected-for-an-unknown-configuration-id</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3MetricsCfgGetRejectedForAnUnknownConfigurationId
{
    /// <summary>
    /// Reading a metrics configuration id that was never written is NoSuchConfiguration, with its
    /// exact message, the list of ids unaffected by the failed read, and a sibling id still resolving
    /// with its filter intact.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-metrics-cfg-get-rejected-for-an-unknown-configuration-id")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-scn-met-");
        await S3Fidelity.PutMetrics(s3, bucket, S3Fidelity.Metrics("Real", S3Fidelity.MetricsTag("priority", "high")));
        // The .NET SDK answers GetBucketMetricsConfiguration's 404 as an empty success; the refusal is read off the wire.
        var error = await S3Fidelity.MetricsGetError(ctx, bucket, "NeverWritten");
        Ensure(
            error.Code == "NoSuchConfiguration",
            "reading a metrics configuration id that does not exist must raise NoSuchConfiguration; got " +
            $"{Py.Repr(error.Code)}. A 200 carrying just the requested id is a valid filter-less document, so this is " +
            "the one place the over-permissive answer is invisible");
        Ensure(
            error.Message == "The specified configuration does not exist.",
            $"NoSuchConfiguration must carry S3's own message; got {Py.Repr(error.Message)}");
        var ids = await S3Fidelity.MetricsIds(s3, bucket);
        Ensure(
            ids.SequenceEqual(["Real"]),
            "the effect must be absent: the failed read must not have created anything, so the bucket " +
            $"should still list exactly ['Real']; it lists {Py.Repr(ids)}");
        var control = await S3Fidelity.GetMetrics(s3, bucket, "Real");
        Ensure(
            Py.Equal(control.GetValueOrDefault("Filter"), S3Fidelity.Dict(("Tag", S3Fidelity.TagDict("priority", "high")))),
            "the positive control must resolve the configuration that does exist with its tag filter " +
            $"intact; got {Py.Repr(control)} — without it the rejection above is satisfied by an emulator whose " +
            "GetBucketMetricsConfiguration never succeeds");
    }

    private const string Check = "s3-metrics-cfg-get-rejected-for-an-unknown-configuration-id";
}
