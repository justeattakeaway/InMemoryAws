// Translated from behavioral/s3/check_lifecycle_newer_noncurrent_versions_outside_1_to_100_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.lifecycle-newer-noncurrent-versions-outside-1-to-100-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class LifecycleNewerNoncurrentVersionsOutside1To100Rejected
{
    private const string Check = "lifecycle-newer-noncurrent-versions-outside-1-to-100-rejected";
    private static readonly (string?, string?) OutOfRange = (
        "InvalidArgument",
        "'NewerNoncurrentVersions' for NoncurrentVersionExpiration action must be a positive integer and not exceed 100");

    /// <summary>
    /// A noncurrent-expiration rule may retain 1 to 100 newer noncurrent versions: 100 is stored,
    /// while 101 and 0 are refused and leave the stored rule as it was.
    /// </summary>
    [Test]
    [DisplayName("s3.lifecycle-newer-noncurrent-versions-outside-1-to-100-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-lcnnv-");
        await s3.PutBucketVersioningAsync(new PutBucketVersioningRequest { BucketName = bucket, VersioningConfig = new S3BucketVersioningConfig { Status = VersionStatus.Enabled } });

        await S3Fidelity.PutLifecycle(s3, bucket, Rule(100));
        var stored = await Converged(ctx, s3, bucket, [100]);
        Ensure(Py.Equal(stored, new List<object?> { 100 }), $"the rule retaining 100 versions read back as {Py.Repr(stored)}");

        var got = await S3Fidelity.ErrorPair(() => S3Fidelity.PutLifecycle(s3, bucket, Rule(101)), "the lifecycle configuration was accepted: 200");
        Ensure(got == OutOfRange, $"NewerNoncurrentVersions=101 was refused with {S3Fidelity.Repr(got)}");
        stored = await StoredCounts(s3, bucket);
        Ensure(Py.Equal(stored, new List<object?> { 100 }), $"after the refused 101 the stored rule reads {Py.Repr(stored)}, expected [100]");

        got = await S3Fidelity.ErrorPair(() => S3Fidelity.PutLifecycle(s3, bucket, Rule(0)), "the lifecycle configuration was accepted: 200");
        Ensure(got == OutOfRange, $"NewerNoncurrentVersions=0 was refused with {S3Fidelity.Repr(got)}");
        stored = await StoredCounts(s3, bucket);
        Ensure(Py.Equal(stored, new List<object?> { 100 }), $"after the refused 0 the stored rule reads {Py.Repr(stored)}, expected [100]");

        await S3Fidelity.PutLifecycle(s3, bucket, Rule(1));
        stored = await Converged(ctx, s3, bucket, [1]);
        Ensure(Py.Equal(stored, new List<object?> { 1 }), $"the rule retaining 1 version read back as {Py.Repr(stored)}");
    }

    private static LifecycleRule Rule(int count) => new()
    {
        Id = "keep-newest-noncurrent",
        Status = LifecycleRuleStatus.Enabled,
        Filter = new LifecycleFilter { Prefix = "archive/" },
        NoncurrentVersionExpiration = new LifecycleRuleNoncurrentVersionExpiration { NoncurrentDays = 30, NewerNoncurrentVersions = count },
    };

    /// <summary><c>_stored_counts</c>: each stored rule's <c>NewerNoncurrentVersions</c>.</summary>
    private static async Task<List<object?>?> StoredCounts(IAmazonS3 s3, string bucket)
    {
        var (rules, _) = await S3Fidelity.LifecycleRules(s3, bucket);
        return rules?.Select(r => ((Dictionary<string, object?>)r["NoncurrentVersionExpiration"]!).GetValueOrDefault("NewerNoncurrentVersions")).ToList();
    }

    /// <summary><c>_converged</c>: polls the stored rule until it reads <paramref name="want"/>; a lifecycle write may surface late.</summary>
    private static async Task<List<object?>?> Converged(FidelityContext ctx, IAmazonS3 s3, string bucket, List<object?> want)
    {
        var deadline = Math.Max(10.0, Math.Min(120.0, ctx.TimeLeftSeconds - 30.0));
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var seen = await StoredCounts(s3, bucket);
            if (Py.Equal(seen, want) || clock.Elapsed.TotalSeconds > deadline)
            {
                return seen;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
