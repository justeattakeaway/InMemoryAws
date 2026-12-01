// Translated from behavioral/s3/check_lifecycle_noncurrent_expiration_keeping_101_newer_versions_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.lifecycle-noncurrent-expiration-keeping-101-newer-versions-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class LifecycleNoncurrentExpirationKeeping101NewerVersionsRejected
{
    private const string Check = "lifecycle-noncurrent-expiration-keeping-101-newer-versions-rejected";
    private static readonly (string?, string?) Expected = (
        "InvalidArgument",
        "'NewerNoncurrentVersions' for NoncurrentVersionExpiration action must be a positive integer and not exceed 100");

    /// <summary>
    /// A noncurrent-version expiration may retain at most 100 newer versions: 100 is stored,
    /// 101 is refused with its exact message and leaves the stored rule as it was.
    /// </summary>
    [Test]
    [DisplayName("s3.lifecycle-noncurrent-expiration-keeping-101-newer-versions-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-nncv-exp-");
        await s3.PutBucketVersioningAsync(new PutBucketVersioningRequest { BucketName = bucket, VersioningConfig = new S3BucketVersioningConfig { Status = VersionStatus.Enabled } });

        await S3Fidelity.PutLifecycle(s3, bucket, Config(100));
        var kept = await Kept(s3, bucket);
        Ensure(Py.Equal(kept, 100), $"the accepted rule reads back NewerNoncurrentVersions={Py.Repr(kept)}, expected 100");

        var got = await S3Fidelity.ErrorPair(() => S3Fidelity.PutLifecycle(s3, bucket, Config(101)), "the call was expected to be refused but returned");
        Ensure(got == Expected, $"retaining 101 newer versions answered {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(Expected)}");

        kept = await Kept(s3, bucket);
        Ensure(Py.Equal(kept, 100), $"after the refused put the rule reads NewerNoncurrentVersions={Py.Repr(kept)}, not 100");
    }

    private static LifecycleRule Config(int keep) => new()
    {
        Id = "trim-old-versions",
        Filter = new LifecycleFilter { Prefix = "archive/" },
        Status = LifecycleRuleStatus.Enabled,
        NoncurrentVersionExpiration = new LifecycleRuleNoncurrentVersionExpiration { NoncurrentDays = 1, NewerNoncurrentVersions = keep },
    };

    private static async Task<object?> Kept(IAmazonS3 s3, string bucket)
    {
        var rules = await S3Fidelity.StoredLifecycleRules(s3, bucket);
        Ensure(rules.Count == 1, $"expected one lifecycle rule, read back {Py.Repr(rules)}");
        return ((Dictionary<string, object?>)rules[0]["NoncurrentVersionExpiration"]!).GetValueOrDefault("NewerNoncurrentVersions");
    }
}
