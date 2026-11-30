// Translated from behavioral/s3/check_s3_metrics_cfg_new_id_rejected_at_one_thousand_until_one_is_deleted.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-metrics-cfg-new-id-rejected-at-one-thousand-until-one-is-deleted</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3MetricsCfgNewIdRejectedAtOneThousandUntilOneIsDeleted
{
    /// <summary>
    /// A bucket at its fixed 1,000 metrics configurations refuses a new Id with TooManyConfigurations, still accepts a replace, and accepts the new Id once one is deleted.
    /// The limit counts distinct Ids, so deleting a configuration frees exactly one slot.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-metrics-cfg-new-id-rejected-at-one-thousand-until-one-is-deleted")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-met-max-");
        Task Put(string cfgId, string prefix) => S3Fidelity.PutMetrics(s3, bucket, S3Fidelity.Metrics(cfgId, S3Fidelity.MetricsPrefix(prefix)));

        // The check spreads its 1,000 PUTs over eight threads only to save wall-clock time; here they run in turn.
        for (var i = 0; i < Limit; i++)
        {
            await Put($"m{i:D4}", $"p{i:D4}/");
        }

        Ensure((await S3Fidelity.MetricsIds(s3, bucket)).Count == Limit, "all 1,000 configurations must be stored before the limit is probed");
        var error = await S3Fidelity.Error(() => Put("extra", "extra/"), "the call succeeded; real AWS rejects it, so there is no error");
        Ensure(
            (error.Code, error.Message) == ("TooManyConfigurations", LimitMessage),
            $"the 1,001st Id must be refused with the 1,000-configuration limit message; got {Py.Repr((error.Code, error.Message))}");
        var ids = await S3Fidelity.MetricsIds(s3, bucket);
        Ensure(
            ids.Count == Limit && !ids.Contains("extra"),
            $"the refused Id must not be stored: {ids.Count} configurations, 'extra' listed: {Py.Repr(ids.Contains("extra"))}");

        // A replace of an existing Id at the limit is not a new configuration.
        await Put("m0000", "replaced/");
        var gotCfg = await S3Fidelity.GetMetrics(s3, bucket, "m0000");
        Ensure(
            Py.Equal(gotCfg, S3Fidelity.Dict(("Id", "m0000"), ("Filter", S3Fidelity.Dict(("Prefix", "replaced/"))))),
            $"a replace at the limit must be stored; GET returned {Py.Repr(gotCfg)}");

        // Restore: deleting one configuration frees one slot for the identical refused PUT.
        await S3Fidelity.DeleteMetrics(s3, bucket, "m0999");
        await Put("extra", "extra/");
        var extra = await S3Fidelity.GetMetrics(s3, bucket, "extra");
        Ensure(
            Py.Equal(extra, S3Fidelity.Dict(("Id", "extra"), ("Filter", S3Fidelity.Dict(("Prefix", "extra/"))))),
            $"after a delete the previously refused Id must be stored; GET returned {Py.Repr(extra)}");
        ids = await S3Fidelity.MetricsIds(s3, bucket);
        Ensure(
            ids.Count == Limit && !ids.Contains("m0999") && ids.Contains("extra"),
            $"the bucket must hold 1,000 configurations with 'm0999' swapped for 'extra'; it holds " +
            $"{ids.Count}, 'm0999' listed: {Py.Repr(ids.Contains("m0999"))}, 'extra' listed: {Py.Repr(ids.Contains("extra"))}");
        error = await S3Fidelity.Error(() => Put("extra-2", "extra-2/"), "the call succeeded; real AWS rejects it, so there is no error");
        Ensure(
            (error.Code, error.Message) == ("TooManyConfigurations", LimitMessage),
            $"back at the limit a further new Id must be refused again; got {Py.Repr((error.Code, error.Message))}");
    }

    private const string Check = "s3-metrics-cfg-new-id-rejected-at-one-thousand-until-one-is-deleted";

    private const int Limit = 1000;

    private const string LimitMessage = "You have attempted to create more configurations than the 1000 allowed.";
}
