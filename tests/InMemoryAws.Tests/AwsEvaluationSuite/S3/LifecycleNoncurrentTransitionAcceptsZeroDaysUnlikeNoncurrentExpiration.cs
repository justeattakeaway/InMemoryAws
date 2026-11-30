// Translated from behavioral/s3/check_lifecycle_noncurrent_transition_accepts_zero_days_unlike_noncurrent_expiration.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.lifecycle-noncurrent-transition-accepts-zero-days-unlike-noncurrent-expiration</summary>
[Category("AwsEvaluationSuite")]
public sealed class LifecycleNoncurrentTransitionAcceptsZeroDaysUnlikeNoncurrentExpiration
{
    private const string Check = "lifecycle-noncurrent-transition-accepts-zero-days-unlike-noncurrent-expiration";
    private static readonly string[] Classes = ["STANDARD_IA", "INTELLIGENT_TIERING", "GLACIER_IR", "GLACIER", "DEEP_ARCHIVE"];

    /// <summary>
    /// NoncurrentDays=0 is legal in a NoncurrentVersionTransition to each transition class and reads
    /// back as 0, while the same zero in a NoncurrentVersionExpiration is refused and stores nothing.
    /// </summary>
    [Test]
    [DisplayName("s3.lifecycle-noncurrent-transition-accepts-zero-days-unlike-noncurrent-expiration")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-ncz-");
        await s3.PutBucketVersioningAsync(new PutBucketVersioningRequest { BucketName = bucket, VersioningConfig = new S3BucketVersioningConfig { Status = VersionStatus.Enabled } });

        var expiry = new LifecycleRule
        {
            Id = "nc-zero-expiry",
            Status = LifecycleRuleStatus.Enabled,
            Filter = new LifecycleFilter { Prefix = "expiry/" },
            NoncurrentVersionExpiration = new LifecycleRuleNoncurrentVersionExpiration { NoncurrentDays = 0 },
        };
        var refused = await S3Fidelity.ErrorPair(() => S3Fidelity.PutLifecycle(s3, bucket, expiry), "the call was expected to be refused but returned");
        Ensure(
            refused == ("InvalidArgument", "'NoncurrentDays' for NoncurrentVersionExpiration action must be a positive integer"),
            $"a zero-day NoncurrentVersionExpiration answered {S3Fidelity.Repr(refused)}");
        var absent = await S3Fidelity.LifecycleRefusal(ctx, bucket);
        Ensure(absent == S3Fidelity.NoLifecycle, $"after the refused configuration the bucket read back {S3Fidelity.Repr(absent)}");

        var rules = Classes.Select(TransitionRule).ToArray();
        await S3Fidelity.PutLifecycle(s3, bucket, rules);
        var want = rules.Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        var stored = await RulesById(ctx, s3, bucket, want);
        Ensure(stored.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(want), $"stored rule ids {Py.Repr(stored.Keys.Order(StringComparer.Ordinal).ToList())}, expected {Py.Repr(want.Order(StringComparer.Ordinal).ToList())}");
        foreach (var cls in Classes)
        {
            var got = stored[$"nc-zero-{cls.ToLowerInvariant()}"];
            var wantTransitions = new List<object?> { new Dictionary<string, object?> { ["NoncurrentDays"] = 0, ["StorageClass"] = cls } };
            Ensure(Py.Equal(got.GetValueOrDefault("NoncurrentVersionTransitions"), wantTransitions), $"{cls} rule stored its transitions as {Py.Repr(got.GetValueOrDefault("NoncurrentVersionTransitions"))}");
            var wantFilter = new Dictionary<string, object?> { ["Prefix"] = $"{cls.ToLowerInvariant()}/" };
            Ensure(Py.Equal(got.GetValueOrDefault("Filter"), wantFilter), $"{cls} rule stored its filter as {Py.Repr(got.GetValueOrDefault("Filter"))}");
            Ensure(Py.Equal(got.GetValueOrDefault("Status"), "Enabled"), $"{cls} rule stored status {Py.Repr(got.GetValueOrDefault("Status"))}");
        }
    }

    private static LifecycleRule TransitionRule(string cls) =>
        S3Fidelity.NoncurrentTransitionRule($"nc-zero-{cls.ToLowerInvariant()}", $"{cls.ToLowerInvariant()}/", [(0, cls)]);

    /// <summary><c>_rules_by_id</c>: the stored rules keyed by ID, read until every wanted ID is present or the time is up.</summary>
    private static async Task<Dictionary<string, Dictionary<string, object?>>> RulesById(FidelityContext ctx, IAmazonS3 s3, string bucket, HashSet<string> want)
    {
        var budget = Math.Max(5.0, Math.Min(60.0, ctx.TimeLeftSeconds - 30.0));
        var read = await S3Fidelity.PollLifecycleRules(s3, bucket, r => want.IsSubsetOf(ById(r).Keys), budget);
        return ById(read);

        static Dictionary<string, Dictionary<string, object?>> ById(object? read) =>
            (read as List<Dictionary<string, object?>> ?? []).ToDictionary(r => (string)r["ID"]!, StringComparer.Ordinal);
    }
}
