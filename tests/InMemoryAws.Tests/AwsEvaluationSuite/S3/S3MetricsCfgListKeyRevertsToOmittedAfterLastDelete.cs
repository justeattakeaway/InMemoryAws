// Translated from behavioral/s3/check_s3_metrics_cfg_list_key_reverts_to_omitted_after_last_delete.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-metrics-cfg-list-key-reverts-to-omitted-after-last-delete</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3MetricsCfgListKeyRevertsToOmittedAfterLastDelete
{
    /// <summary>
    /// Deleting a bucket's last metrics configuration reverts ListBucketMetricsConfigurations to
    /// OMITTING MetricsConfigurationList, not to returning it empty; the omission is not stuck, so a
    /// fresh Id put afterward brings the key back alone, and deleting that one reverts it again.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-metrics-cfg-list-key-reverts-to-omitted-after-last-delete")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-scn-met-");
        await S3Fidelity.PutMetrics(s3, bucket, S3Fidelity.Metrics("Temp"));
        var present = (await S3Fidelity.ListMetricsPage(s3, bucket)).MetricsConfigurationList;
        Ensure(
            present is not null && present.Select(c => c.MetricsId).SequenceEqual(["Temp"]),
            "the bucket must report exactly one configuration named 'Temp' before deletion; " +
            $"MetricsConfigurationList came back {Py.Repr(present?.Select(S3Fidelity.Boto).ToList())}");
        await S3Fidelity.DeleteMetrics(s3, bucket, "Temp");
        var firstRevert = S3Fidelity.Boto(await S3Fidelity.ListMetricsPage(s3, bucket));
        Ensure(
            Py.Equal(firstRevert, S3Fidelity.Dict(("IsTruncated", false))),
            "a bucket whose last metrics configuration was just deleted must OMIT " +
            $"MetricsConfigurationList rather than return it empty; the response body was {Py.Repr(firstRevert)}");
        // The .NET SDK answers GetBucketMetricsConfiguration's 404 as an empty success; the refusal is read off the wire.
        var error = await S3Fidelity.MetricsGetError(ctx, bucket, "Temp");
        Ensure(error.Code == "NoSuchConfiguration", $"a Get of the just-deleted Id must fail that way; got {Py.Repr(error.Code)}");
        Ensure(error.Message == "The specified configuration does not exist.", error.Message ?? "None");
        await S3Fidelity.PutMetrics(s3, bucket, S3Fidelity.Metrics("Temp2"));
        var reappeared = (await S3Fidelity.ListMetricsPage(s3, bucket)).MetricsConfigurationList;
        Ensure(
            reappeared is not null && reappeared.Select(c => c.MetricsId).SequenceEqual(["Temp2"]),
            "the omitted key must not be stuck: putting a new configuration after the bucket's last one " +
            "was deleted must bring MetricsConfigurationList back with exactly the new Id 'Temp2', " +
            $"neither empty nor still carrying the deleted 'Temp'; got {Py.Repr(reappeared?.Select(S3Fidelity.Boto).ToList())}");
        await S3Fidelity.DeleteMetrics(s3, bucket, "Temp2");
        var body = S3Fidelity.Boto(await S3Fidelity.ListMetricsPage(s3, bucket));
        Ensure(
            !body.ContainsKey("MetricsConfigurationList"),
            "deleting this second, unrelated last configuration must OMIT MetricsConfigurationList " +
            "again, proving the revert-to-omitted behaviour is not a one-time artifact of the bucket's " +
            $"first-ever delete; the response body was {Py.Repr(body)}");
        Ensure(
            Equals(body.GetValueOrDefault("IsTruncated"), false),
            $"the post-delete response must still carry IsTruncated=False; body was {Py.Repr(body)}");
    }

    private const string Check = "s3-metrics-cfg-list-key-reverts-to-omitted-after-last-delete";
}
