// Translated from behavioral/s3/check_s3_lcp_glacier_transition_before_onezone_ia_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lcp-glacier-transition-before-onezone-ia-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3LcpGlacierTransitionBeforeOnezoneIaRejected
{
    private const string Check = "s3-lcp-glacier-transition-before-onezone-ia-rejected";
    private const string BadMessage =
        "'Days' in the 'Transition' action for StorageClass 'GLACIER' for filter "
        + "'(prefix=tiered/)' must be greater than 'Days' in the 'Transition' action for "
        + "StorageClass 'ONEZONE_IA' for filter '(prefix=tiered/)'";

    /// <summary>
    /// A GLACIER transition scheduled before its ONEZONE_IA transition in one rule is InvalidArgument.
    /// The same ordering rule that pins STANDARD_IA ahead of GLACIER applies when ONEZONE_IA is the warm
    /// class, and the refused write leaves the bucket's existing configuration untouched.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lcp-glacier-transition-before-onezone-ia-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3LcpFidelity.MakeBucket(ctx, Check);

        // Positive control: a valid warm -> cold order, ONEZONE_IA ahead of GLACIER.
        var before = await S3LcpFidelity.PutControl(s3, bucket, [S3Fidelity.TransitionRule("onezone-then-glacier", "tiered/", [(30, "ONEZONE_IA"), (60, "GLACIER")])]);

        // The ONE thing broken relative to the control: GLACIER scheduled before ONEZONE_IA.
        var got = await S3LcpFidelity.Error(() => S3Fidelity.PutLifecycle(s3, bucket, S3Fidelity.TransitionRule("glacier-then-onezone", "tiered/", [(30, "GLACIER"), (60, "ONEZONE_IA")])));
        Ensure(
            got == ("InvalidArgument", BadMessage),
            $"GLACIER@30 -> ONEZONE_IA@60 in one rule must be refused ('InvalidArgument', {Py.Repr(BadMessage)}); got {S3Fidelity.Repr(got)}");

        // Effect absent: the refused write replaced nothing.
        await S3LcpFidelity.AssertUnchanged(s3, bucket, before);
    }
}
