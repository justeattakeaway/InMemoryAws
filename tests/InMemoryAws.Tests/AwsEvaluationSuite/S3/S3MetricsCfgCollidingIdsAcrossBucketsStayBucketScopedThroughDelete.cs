// Translated from behavioral/s3/check_s3_metrics_cfg_colliding_ids_across_buckets_stay_bucket_scoped_through_delete.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-metrics-cfg-colliding-ids-across-buckets-stay-bucket-scoped-through-delete</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3MetricsCfgCollidingIdsAcrossBucketsStayBucketScopedThroughDelete
{
    /// <summary>
    /// A metrics configuration Id is scoped to its own bucket, through create, list and delete.
    /// Two buckets using the identical Id must keep independent filters, and deleting one must not
    /// touch the other — a per-account key would make a multi-bucket walk cross-attribute filters.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-metrics-cfg-colliding-ids-across-buckets-stay-bucket-scoped-through-delete")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var tagged = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-scn-met-tag-");
        var prefixed = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-scn-met-pfx-");
        await S3Fidelity.PutMetrics(s3, tagged, S3Fidelity.Metrics("Shared", S3Fidelity.MetricsTag("priority", "high")));
        await S3Fidelity.PutMetrics(s3, prefixed, S3Fidelity.Metrics("Shared", S3Fidelity.MetricsPrefix("important/")));
        var tagWant = S3Fidelity.Dict(("Id", "Shared"), ("Filter", S3Fidelity.Dict(("Tag", S3Fidelity.TagDict("priority", "high")))));
        var prefixWant = S3Fidelity.Dict(("Id", "Shared"), ("Filter", S3Fidelity.Dict(("Prefix", "important/"))));

        var taggedCfg = await OnlyConfig(s3, tagged);
        Ensure(
            Py.Equal(taggedCfg, tagWant),
            $"bucket {Py.Repr(tagged)} must report its OWN tag filter for Id 'Shared', not the sibling " +
            $"bucket's prefix filter; got {Py.Repr(taggedCfg)}");
        var prefixedCfg = await OnlyConfig(s3, prefixed);
        Ensure(
            Py.Equal(prefixedCfg, prefixWant),
            $"bucket {Py.Repr(prefixed)} must report its OWN prefix filter for Id 'Shared', not the sibling " +
            $"bucket's tag filter; got {Py.Repr(prefixedCfg)}");

        await S3Fidelity.DeleteMetrics(s3, tagged, "Shared");
        var afterDelete = S3Fidelity.Boto(await S3Fidelity.ListMetricsPage(s3, tagged));
        Ensure(
            !afterDelete.ContainsKey("MetricsConfigurationList"),
            $"after deleting its only configuration, {Py.Repr(tagged)} must OMIT MetricsConfigurationList " +
            $"entirely rather than return it empty; the response body was {Py.Repr(afterDelete)}");
        // The .NET SDK answers GetBucketMetricsConfiguration's 404 as an empty success; the refusal is read off the wire.
        var error = await S3Fidelity.MetricsGetError(ctx, tagged, "Shared");
        Ensure(
            (error.Code, error.Message) == ("NoSuchConfiguration", "The specified configuration does not exist."),
            $"GetBucketMetricsConfiguration('Shared') on {Py.Repr(tagged)} must fail NoSuchConfiguration once " +
            $"deleted; got {Py.Repr((error.Code, error.Message))}");

        // The independent read, at the bucket the delete above never named: deleting Id 'Shared' on
        // `tagged` must leave the identically-Id'd configuration on `prefixed` completely untouched.
        var stillThere = await OnlyConfig(s3, prefixed);
        Ensure(
            Py.Equal(stillThere, prefixWant),
            $"deleting Id 'Shared' on {Py.Repr(tagged)} must not affect the unrelated bucket {Py.Repr(prefixed)}; " +
            $"its configuration is now {Py.Repr(stillThere)}");
    }

    private const string Check = "s3-metrics-cfg-colliding-ids-across-buckets-stay-bucket-scoped-through-delete";

    /// <summary>The bucket's sole metrics configuration; fails loudly if that is not exactly what is there.</summary>
    private static async Task<Dictionary<string, object?>> OnlyConfig(IAmazonS3 s3, string bucket)
    {
        var configs = (await S3Fidelity.ListMetricsPage(s3, bucket)).MetricsConfigurationList;
        Ensure(
            configs is { Count: 1 },
            $"bucket {Py.Repr(bucket)} must carry exactly one metrics configuration; got {Py.Repr(configs?.Select(S3Fidelity.Boto).ToList())}");
        return S3Fidelity.Boto(configs![0]);
    }
}
