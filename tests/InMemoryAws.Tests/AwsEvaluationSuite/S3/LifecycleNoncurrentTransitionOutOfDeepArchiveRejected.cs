// Translated from behavioral/s3/check_lifecycle_noncurrent_transition_out_of_deep_archive_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.lifecycle-noncurrent-transition-out-of-deep-archive-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class LifecycleNoncurrentTransitionOutOfDeepArchiveRejected
{
    private const string Check = "lifecycle-noncurrent-transition-out-of-deep-archive-rejected";

    /// <summary>
    /// Noncurrent-version transitions cannot leave DEEP_ARCHIVE: GLACIER_IR then DEEP_ARCHIVE is
    /// stored, DEEP_ARCHIVE then GLACIER_IR is refused with InvalidArgument and the stored rule stays.
    /// </summary>
    [Test]
    [DisplayName("s3.lifecycle-noncurrent-transition-out-of-deep-archive-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-lcnc-");
        await s3.PutBucketVersioningAsync(new PutBucketVersioningRequest { BucketName = bucket, VersioningConfig = new S3BucketVersioningConfig { Status = VersionStatus.Enabled } });

        var legal = S3Fidelity.NoncurrentTransitionRule("ir-then-deep", "older/", [(30, "GLACIER_IR"), (150, "DEEP_ARCHIVE")]);
        var illegal = S3Fidelity.NoncurrentTransitionRule("deep-then-ir", "older/", [(30, "DEEP_ARCHIVE"), (150, "GLACIER_IR")]);

        await S3Fidelity.PutLifecycle(s3, bucket, legal);
        var want = Steps(S3Fidelity.BotoRules(legal));
        var got = await Settle(ctx, s3, bucket, want);
        Ensure(Py.Equal(got, want), $"the GLACIER_IR -> DEEP_ARCHIVE noncurrent rule read back as {Py.Repr(got)}");

        var answer = await S3Fidelity.ErrorPair(() => S3Fidelity.PutLifecycle(s3, bucket, illegal), "S3 accepted a configuration it must refuse; response");
        const string expected = "'NoncurrentDays' in the 'NoncurrentVersionTransition' action for StorageClass 'DEEP_ARCHIVE' for filter '(prefix=older/)' must be greater than "
            + "'NoncurrentDays' in the 'NoncurrentVersionTransition' action for StorageClass 'GLACIER_IR' for filter '(prefix=older/)'";
        Ensure(answer == ("InvalidArgument", expected), $"noncurrent DEEP_ARCHIVE@30 -> GLACIER_IR@150 answered {S3Fidelity.Repr(answer)}");

        var kept = Steps(await S3Fidelity.StoredLifecycleRules(s3, bucket));
        Ensure(Py.Equal(kept, want), $"the refused configuration replaced the stored rules with {Py.Repr(kept)}");
    }

    /// <summary><c>_steps</c>: each rule's ID and its noncurrent transitions as (days, class), in day order, by ID.</summary>
    private static List<object?> Steps(List<Dictionary<string, object?>> rules) =>
        [.. rules.OrderBy(r => (string)r["ID"]!, StringComparer.Ordinal).Select(r => (object?)(
            (string)r["ID"]!,
            ((List<Dictionary<string, object?>>)r["NoncurrentVersionTransitions"]!).OrderBy(t => (int)t["NoncurrentDays"]!)
                .Select(t => ((int)t["NoncurrentDays"]!, (string)t["StorageClass"]!)).ToList()))];

    /// <summary><c>_settle</c>: reads the stored rules until they equal <paramref name="want"/> or the check's time runs short.</summary>
    private static async Task<List<object?>?> Settle(FidelityContext ctx, IAmazonS3 s3, string bucket, List<object?> want)
    {
        var budget = Math.Max(20.0, ctx.TimeLeftSeconds - 60.0);
        var read = await S3Fidelity.PollLifecycleRules(s3, bucket, r => r is List<Dictionary<string, object?>> rules && Py.Equal(Steps(rules), want), budget);
        return read is List<Dictionary<string, object?>> found ? Steps(found) : null;
    }
}
