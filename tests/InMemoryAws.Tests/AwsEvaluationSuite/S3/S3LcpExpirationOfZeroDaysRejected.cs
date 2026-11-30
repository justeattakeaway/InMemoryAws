// Translated from behavioral/s3/check_s3_lcp_expiration_of_zero_days_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lcp-expiration-of-zero-days-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3LcpExpirationOfZeroDaysRejected
{
    /// <summary>
    /// A document mixing a valid rule with Expiration.Days=0 is refused InvalidArgument, whole. The
    /// valid rule inside the rejected document does not land either: the PUT is applied atomically,
    /// so the bucket keeps its untouched prior configuration, not a partial merge.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lcp-expiration-of-zero-days-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3LcpFidelity.MakeBucket(ctx);

        // Positive control: a valid two-rule configuration lands and settles, so the refusal below is
        // about the one broken rule and not about the bucket, the API, or a single-rule special case.
        LifecycleRule[] control = [S3LcpFidelity.Expiring("keep-a", "keep-a/", 30), S3LcpFidelity.Expiring("keep-b", "keep-b/", 60)];
        var before = await S3LcpFidelity.PutControl(s3, bucket, control, [.. S3LcpFidelity.Ids(control).Order(StringComparer.Ordinal)]);

        // One rule carried over unchanged from the control, one broken: Expiration.Days=0.
        var (code, message) = await S3LcpFidelity.Error(
            () => S3Fidelity.PutLifecycle(s3, bucket, S3LcpFidelity.Expiring("keep-a", "keep-a/", 30), S3LcpFidelity.Expiring("zero", "zero/", 0)),
            "the call succeeded; real AWS rejects it, so there is no error code");
        Ensure(
            (code, message) == ("InvalidArgument", "'Days' for Expiration action must be a positive integer"),
            $"expected (InvalidArgument, \"'Days' for Expiration action must be a positive integer\"), got {S3Fidelity.Repr((code, message))}");

        // Effect absent: neither the broken rule NOR the one valid rule carried in the same rejected
        // document landed -- the whole PUT was refused, not merged or partially applied.
        await S3LcpFidelity.AssertUnchanged(s3, bucket, before, $"the configuration on {bucket} after the refused mixed write");
    }
}
