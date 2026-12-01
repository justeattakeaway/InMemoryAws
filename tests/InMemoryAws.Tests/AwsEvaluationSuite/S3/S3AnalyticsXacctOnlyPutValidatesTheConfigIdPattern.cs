// Translated from behavioral/s3/check_s3_analytics_xacct_only_put_validates_the_config_id_pattern.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-analytics-xacct-only-put-validates-the-config-id-pattern</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3AnalyticsXacctOnlyPutValidatesTheConfigIdPattern
{
    /// <summary>The foreign account the export declares.</summary>
    private static readonly string Foreign = new('1', 12);

    /// <summary>Put's refusal of a configuration Id outside <c>^[a-zA-Z0-9-_.]+$</c>, as real S3 returns it.</summary>
    private static readonly (string?, string?) BadIdError = ("InvalidConfigId", @"Config Id does not match the pattern ^[a-zA-Z0-9\-_.]+$");

    /// <summary>Get and Delete never validate the pattern; an unmatched Id of any shape is a plain not-found.</summary>
    private static readonly (string?, string?) NoSuchConfig = ("NoSuchConfiguration", "The specified configuration does not exist.");

    /// <summary>
    /// Only Put validates the config Id pattern; Get and Delete treat any unmatched Id as not-found.
    /// A space or `/` makes Put answer InvalidConfigId, but the same Id handed to Get or Delete on an
    /// otherwise-empty bucket is NoSuchConfiguration: those two never run the pattern check at all.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-analytics-xacct-only-put-validates-the-config-id-pattern")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-ana-");
        const string bad = "bad id/x";

        var error = await S3Fidelity.Error(
            () => S3Fidelity.PutAnalytics(s3, bucket, S3Fidelity.AnalyticsExport(bad, S3Fidelity.AnalyticsDestinationArn("pat"), account: Foreign)),
            "the call SUCCEEDED where real AWS rejects it");
        var got = (error.Code, error.Message);
        Ensure(got == BadIdError, $"Put on a malformed Id must be rejected {Py.Repr(BadIdError)}; got {Py.Repr(got)}");
        // The .NET SDK answers GetBucketAnalyticsConfiguration's 404 as an empty success; the refusal is read off the wire.
        error = await S3Fidelity.AnalyticsGetError(ctx, bucket, bad);
        got = (error.Code, error.Message);
        Ensure(
            got == NoSuchConfig,
            $"Get never validates the pattern, so the same malformed Id must be {Py.Repr(NoSuchConfig)}, not " +
            $"InvalidConfigId, on an empty bucket; got {Py.Repr(got)}");
        error = await S3Fidelity.Error(
            () => s3.DeleteBucketAnalyticsConfigurationAsync(new DeleteBucketAnalyticsConfigurationRequest { BucketName = bucket, AnalyticsId = bad }),
            "the call SUCCEEDED where real AWS rejects it");
        got = (error.Code, error.Message);
        Ensure(
            got == NoSuchConfig,
            $"Delete never validates the pattern either, so the malformed Id must be {Py.Repr(NoSuchConfig)}, not " +
            $"InvalidConfigId, on an empty bucket; got {Py.Repr(got)}");

        // Positive control: a well-formed Id is written, then read and removed through the same calls.
        const string good = "Az09-_.x";
        var sentConfiguration = S3Fidelity.AnalyticsExport(good, S3Fidelity.AnalyticsDestinationArn("pat"), account: Foreign);
        var sent = S3Fidelity.Boto(sentConfiguration);
        await S3Fidelity.PutAnalytics(s3, bucket, sentConfiguration);
        var gotCfg = S3Fidelity.Boto(await S3Fidelity.GetAnalytics(s3, bucket, good));
        Ensure(Py.Equal(gotCfg, sent), $"the control Get on the written Id must return it; sent {Py.Repr(sent)}, got {Py.Repr(gotCfg)}");
        await s3.DeleteBucketAnalyticsConfigurationAsync(new DeleteBucketAnalyticsConfigurationRequest { BucketName = bucket, AnalyticsId = good });
        var ids = await S3Fidelity.AnalyticsIds(s3, bucket);
        Ensure(ids.Count == 0, $"the control Delete must remove the only configuration; the bucket lists {Py.Repr(ids)}");
    }
}
