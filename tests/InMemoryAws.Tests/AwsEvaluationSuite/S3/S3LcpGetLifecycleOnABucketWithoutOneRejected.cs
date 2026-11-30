// Translated from behavioral/s3/check_s3_lcp_get_lifecycle_on_a_bucket_without_one_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lcp-get-lifecycle-on-a-bucket-without-one-rejected</summary>
/// <remarks>
/// The refusals are read off the wire: the .NET SDK answers NoSuchLifecycleConfiguration as an
/// empty configuration.
/// </remarks>
[Category("AwsEvaluationSuite")]
public sealed class S3LcpGetLifecycleOnABucketWithoutOneRejected
{
    /// <summary>
    /// GetBucketLifecycleConfiguration answers NoSuchLifecycleConfiguration (404) for a bucket that
    /// exists but was never configured, and NoSuchBucket for one that was never created -- distinct
    /// codes a caller tells apart. A sibling with a live configuration pins the refusal to state, not API.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lcp-get-lifecycle-on-a-bucket-without-one-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var control = await S3LcpFidelity.MakeBucket(ctx);
        var bare = await S3LcpFidelity.MakeBucket(ctx);
        await S3Fidelity.PutLifecycle(s3, control, S3LcpFidelity.Expiring("control", null, 30));
        var read = await S3LcpFidelity.SettledLifecycle(s3, control, r => S3LcpFidelity.RuleIds(r).SequenceEqual(["control"]), $"the control configuration on {control}");
        Ensure(
            Py.Equal(S3LcpFidelity.Rules(read)[0]["Expiration"], new Dictionary<string, object?> { ["Days"] = 30 }),
            $"control rule reads {Py.Repr(S3LcpFidelity.Rules(read))}");

        var error = await S3Fidelity.RawError(ctx, "GET", $"{bare}?lifecycle", $"GET on {Py.Repr(bare)}, which never had a lifecycle configuration, succeeded");
        var got = (error.Code, error.Message);
        var status = (int)error.StatusCode;
        Ensure(
            got == S3Fidelity.NoLifecycle,
            "GET on an existing, unconfigured bucket: expected NoSuchLifecycleConfiguration with its "
            + $"known message, got {S3Fidelity.Repr(got)}");
        Ensure(status == 404, $"NoSuchLifecycleConfiguration arrived with HTTP {status}, expected 404");
        await s3.HeadBucketAsync(new HeadBucketRequest { BucketName = bare }); // the bucket itself exists; the refusal is about its configuration

        var ghost = FidelityContext.UniqueName("sim2real-lcp-ghost-");
        got = await S3Fidelity.LifecycleRefusal(ctx, ghost);
        Ensure(
            got == ("NoSuchBucket", "The specified bucket does not exist"),
            "GET on a bucket that was never created: expected NoSuchBucket, not the configuration's "
            + $"own not-found code, got {S3Fidelity.Repr(got)}");
    }
}
