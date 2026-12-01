// Translated from behavioral/s3/check_lifecycle_noncurrent_intelligent_tiering_after_one_zone_ia_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.lifecycle-noncurrent-intelligent-tiering-after-one-zone-ia-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class LifecycleNoncurrentIntelligentTieringAfterOneZoneIaRejected
{
    private const string Check = "lifecycle-noncurrent-intelligent-tiering-after-one-zone-ia-rejected";
    private const string Prefix = "history/";

    /// <summary>
    /// Noncurrent-version transitions follow the same waterfall as current ones: STANDARD_IA
    /// then INTELLIGENT_TIERING is stored, ONEZONE_IA then INTELLIGENT_TIERING is refused.
    /// </summary>
    [Test]
    [DisplayName("s3.lifecycle-noncurrent-intelligent-tiering-after-one-zone-ia-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-lcit4-");
        await s3.PutBucketVersioningAsync(new PutBucketVersioningRequest { BucketName = bucket, VersioningConfig = new S3BucketVersioningConfig { Status = VersionStatus.Enabled } });

        (int, string)[] accepted = [(30, "STANDARD_IA"), (60, "INTELLIGENT_TIERING")];
        await S3Fidelity.PutLifecycle(s3, bucket, S3Fidelity.NoncurrentTransitionRule("old-versions", Prefix, accepted));
        var read = await S3Fidelity.StoredNoncurrentTransitions(s3, bucket);
        Ensure(read.SequenceEqual(accepted), $"noncurrent STANDARD_IA then INTELLIGENT_TIERING read as {Py.Repr(read)}");

        var got = await S3Fidelity.ErrorPair(
            () => S3Fidelity.PutLifecycle(s3, bucket, S3Fidelity.NoncurrentTransitionRule("old-versions", Prefix, [(30, "ONEZONE_IA"), (60, "INTELLIGENT_TIERING")])),
            "the noncurrent rule was accepted");
        (string?, string?) want = (
            "InvalidArgument",
            $"'NoncurrentDays' in the 'NoncurrentVersionTransition' action for StorageClass 'ONEZONE_IA' for filter '(prefix={Prefix})' must be greater than "
            + $"'NoncurrentDays' in the 'NoncurrentVersionTransition' action for StorageClass 'INTELLIGENT_TIERING' for filter '(prefix={Prefix})'");
        Ensure(got == want, $"noncurrent ONEZONE_IA then INTELLIGENT_TIERING gave {S3Fidelity.Repr(got)}, not {S3Fidelity.Repr(want)}");

        var remaining = await S3Fidelity.StoredNoncurrentTransitions(s3, bucket);
        Ensure(remaining.SequenceEqual(accepted), $"the refusal altered the noncurrent transitions: {Py.Repr(remaining)}");
    }
}
