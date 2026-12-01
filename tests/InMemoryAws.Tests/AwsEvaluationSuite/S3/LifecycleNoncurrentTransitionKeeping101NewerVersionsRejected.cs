// Translated from behavioral/s3/check_lifecycle_noncurrent_transition_keeping_101_newer_versions_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.lifecycle-noncurrent-transition-keeping-101-newer-versions-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class LifecycleNoncurrentTransitionKeeping101NewerVersionsRejected
{
    private const string Check = "lifecycle-noncurrent-transition-keeping-101-newer-versions-rejected";
    private const string Action = "NoncurrentVersionTransition";
    private static readonly (string?, string?) Expected = (
        "InvalidArgument",
        $"'NewerNoncurrentVersions' for {Action} action must be a positive integer and not exceed 100");

    /// <summary>
    /// A noncurrent-version transition may hold back at most 100 newer versions: 100 is stored,
    /// 101 is refused with its exact message and the stored transition is unchanged.
    /// </summary>
    [Test]
    [DisplayName("s3.lifecycle-noncurrent-transition-keeping-101-newer-versions-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-nncv-tr-");
        await s3.PutBucketVersioningAsync(new PutBucketVersioningRequest { BucketName = bucket, VersioningConfig = new S3BucketVersioningConfig { Status = VersionStatus.Enabled } });

        await S3Fidelity.PutLifecycle(s3, bucket, Lifecycle(100));
        var retained = await Retained(s3, bucket);
        Ensure(Py.Equal(retained, 100), $"the stored transition keeps {Py.Repr(retained)} newer versions, expected 100");

        var got = await S3Fidelity.ErrorPair(() => S3Fidelity.PutLifecycle(s3, bucket, Lifecycle(101)), "expected a refusal, got a success");
        Ensure(got == Expected, $"a transition keeping 101 newer versions answered {S3Fidelity.Repr(got)}, wanted {S3Fidelity.Repr(Expected)}");

        retained = await Retained(s3, bucket);
        Ensure(Py.Equal(retained, 100), $"the refused put left the transition keeping {Py.Repr(retained)}, not 100");
    }

    private static LifecycleRule Lifecycle(int retain) => new()
    {
        Id = "tier-noncurrent",
        Filter = new LifecycleFilter { Prefix = "reports/" },
        Status = LifecycleRuleStatus.Enabled,
        NoncurrentVersionTransitions =
        [
            new LifecycleRuleNoncurrentVersionTransition { NoncurrentDays = 30, StorageClass = S3StorageClass.StandardInfrequentAccess, NewerNoncurrentVersions = retain },
        ],
    };

    private static async Task<object?> Retained(IAmazonS3 s3, string bucket)
    {
        var rules = await S3Fidelity.StoredLifecycleRules(s3, bucket);
        Ensure(rules.Count == 1, $"one rule was stored, GetBucketLifecycleConfiguration gave {Py.Repr(rules)}");
        var moves = (List<Dictionary<string, object?>>)rules[0]["NoncurrentVersionTransitions"]!;
        Ensure(moves.Count == 1, $"one noncurrent transition was stored, read back {Py.Repr(moves)}");
        return moves[0].GetValueOrDefault("NewerNoncurrentVersions");
    }
}
