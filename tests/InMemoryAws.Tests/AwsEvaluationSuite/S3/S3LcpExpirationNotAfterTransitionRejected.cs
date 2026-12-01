// Translated from behavioral/s3/check_s3_lcp_expiration_not_after_transition_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lcp-expiration-not-after-transition-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3LcpExpirationNotAfterTransitionRejected
{
    private const string BadMessage = "'Days' in the Expiration action for filter '()' must be greater than 'Days' in the Transition action";

    /// <summary>
    /// A rule that expires objects before its own transition fires is refused InvalidArgument, with the
    /// exact message, and the bucket's existing configuration survives the refused write.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lcp-expiration-not-after-transition-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3LcpFidelity.MakeBucket(ctx);

        // Positive control: a valid configuration lands and settles, so the refusal below is about the
        // one broken field and not about the bucket or the API.
        var before = await S3LcpFidelity.PutControl(s3, bucket, [S3LcpFidelity.KeepControl()]);

        var got = await S3LcpFidelity.Error(() => S3Fidelity.PutLifecycle(s3, bucket, new LifecycleRule
        {
            Id = "inverted",
            Status = LifecycleRuleStatus.Enabled,
            Filter = new LifecycleFilter(),
            Transitions = [new LifecycleTransition { StorageClass = S3StorageClass.Glacier, Days = 90 }],
            Expiration = new LifecycleRuleExpiration { Days = 60 },
        }));
        Ensure(
            got == ("InvalidArgument", BadMessage),
            "Expiration.Days (60) must exceed the GLACIER transition's Days (90): "
            + $"expected ('InvalidArgument', {Py.Repr(BadMessage)}), got {S3Fidelity.Repr(got)}");

        // Effect absent: the refused write replaced nothing.
        await S3LcpFidelity.AssertUnchanged(s3, bucket, before);
    }
}
