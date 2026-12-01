// Translated from behavioral/s3/check_s3_lcp_noncurrent_version_transition_to_standard_storage_class_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lcp-noncurrent-version-transition-to-standard-storage-class-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3LcpNoncurrentVersionTransitionToStandardStorageClassRejected
{
    private const string Check = "s3-lcp-noncurrent-version-transition-to-standard-storage-class-rejected";

    /// <summary>The exact error AWS answers with, confirmed against real S3.</summary>
    private const string BadMessage = "Invalid target Storage class for NoncurrentVersionTransition action";

    /// <summary>
    /// A NoncurrentVersionTransition whose target storage class is STANDARD is refused InvalidArgument,
    /// the same rule Amazon S3 enforces on a current-version Transition, on the noncurrent-version
    /// action's own validation path; the bucket's existing configuration survives the refused write.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lcp-noncurrent-version-transition-to-standard-storage-class-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3LcpFidelity.MakeBucket(ctx, Check, versioned: true);

        // Positive control: a valid configuration lands and settles, so the refusal below is about the
        // one broken field and not about the bucket or the API.
        var before = await S3LcpFidelity.PutControl(s3, bucket, [S3Fidelity.NoncurrentTransitionRule("control", "keep/", [(30, "STANDARD_IA")])]);

        var got = await S3LcpFidelity.Error(() => S3Fidelity.PutLifecycle(s3, bucket, new LifecycleRule
        {
            Id = "std",
            Status = LifecycleRuleStatus.Enabled,
            Filter = new LifecycleFilter(),
            NoncurrentVersionTransitions = [new LifecycleRuleNoncurrentVersionTransition { NoncurrentDays = 5, StorageClass = S3StorageClass.Standard }],
        }));
        Ensure(
            got == ("InvalidArgument", BadMessage),
            "STANDARD is not a valid NoncurrentVersionTransition target storage class: expected "
            + $"('InvalidArgument', {Py.Repr(BadMessage)}), got {S3Fidelity.Repr(got)}");

        // Effect absent: the refused write replaced nothing.
        await S3LcpFidelity.AssertUnchanged(s3, bucket, before);
    }
}
