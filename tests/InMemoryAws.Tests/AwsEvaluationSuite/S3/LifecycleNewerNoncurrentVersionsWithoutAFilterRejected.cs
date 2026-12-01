// Translated from behavioral/s3/check_lifecycle_newer_noncurrent_versions_without_a_filter_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.lifecycle-newer-noncurrent-versions-without-a-filter-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class LifecycleNewerNoncurrentVersionsWithoutAFilterRejected
{
    private const string Check = "lifecycle-newer-noncurrent-versions-without-a-filter-rejected";

    /// <summary>
    /// A rule retaining NewerNoncurrentVersions must carry a Filter: on a legacy rule-level
    /// Prefix it is refused InvalidRequest, while the same action under a Filter is stored.
    /// </summary>
    [Test]
    [DisplayName("s3.lifecycle-newer-noncurrent-versions-without-a-filter-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-lcnv-");
        await s3.PutBucketVersioningAsync(new PutBucketVersioningRequest { BucketName = bucket, VersioningConfig = new S3BucketVersioningConfig { Status = VersionStatus.Enabled } });

        var (code, message) = await S3Fidelity.ErrorPair(
            () => S3Fidelity.PutLifecycle(s3, bucket, new LifecycleRule
            {
                Id = "keep-two",
                Prefix = "ledger/",
                Status = LifecycleRuleStatus.Enabled,
                NoncurrentVersionExpiration = KeepTwo(),
            }),
            "the call was accepted");
        Ensure(
            (code, message) == ("InvalidRequest", "NewerNoncurrentVersions element can only be used in Lifecycle V2."),
            $"NewerNoncurrentVersions on a rule with no Filter answered {S3Fidelity.Repr((code, message))}");

        (code, message) = await S3Fidelity.LifecycleRefusal(ctx, bucket);
        Ensure((code, message) == S3Fidelity.NoLifecycle, $"after the refused put the bucket's lifecycle read answered {S3Fidelity.Repr((code, message))}");

        // The legacy Prefix form itself stays legal when no newer-version count is retained.
        await S3Fidelity.PutLifecycle(s3, bucket, new LifecycleRule
        {
            Id = "days-only",
            Prefix = "ledger/",
            Status = LifecycleRuleStatus.Enabled,
            NoncurrentVersionExpiration = new LifecycleRuleNoncurrentVersionExpiration { NoncurrentDays = 30 },
        });
        var legacy = await RulesOnceShown(ctx, s3, bucket, "days-only");
        var legacySummary = legacy.Select(r => (object?)(r["ID"], r["NoncurrentVersionExpiration"])).ToList();
        var wantLegacy = new List<object?> { ("days-only", new Dictionary<string, object?> { ["NoncurrentDays"] = 30 }) };
        Ensure(Py.Equal(legacySummary, wantLegacy), $"the legacy-prefix rule read back as {Py.Repr(legacy)}");

        var filtered = new LifecycleRule
        {
            Id = "keep-two",
            Filter = new LifecycleFilter { Prefix = "ledger/" },
            Status = LifecycleRuleStatus.Enabled,
            NoncurrentVersionExpiration = KeepTwo(),
        };
        await S3Fidelity.PutLifecycle(s3, bucket, filtered);
        var stored = await RulesOnceShown(ctx, s3, bucket, "keep-two");
        var storedSummary = stored.Select(r => (object?)(r["ID"], r.GetValueOrDefault("Filter"), r["NoncurrentVersionExpiration"])).ToList();
        var boto = S3Fidelity.Boto(filtered);
        var wantStored = new List<object?> { ("keep-two", boto["Filter"], boto["NoncurrentVersionExpiration"]) };
        Ensure(Py.Equal(storedSummary, wantStored), $"the filtered rule read back as {Py.Repr(stored)}");
    }

    private static LifecycleRuleNoncurrentVersionExpiration KeepTwo() => new() { NoncurrentDays = 30, NewerNoncurrentVersions = 2 };

    /// <summary><c>_rules_once_shown</c>: the bucket's rules once a read lists <paramref name="ruleId"/> alone.</summary>
    private static async Task<List<Dictionary<string, object?>>> RulesOnceShown(FidelityContext ctx, IAmazonS3 s3, string bucket, string ruleId)
    {
        var budget = Math.Max(10.0, Math.Min(60.0, ctx.TimeLeftSeconds - 30.0));
        var read = await S3Fidelity.PollLifecycleRules(s3, bucket, r => Ids(r) is [var only] && only == ruleId, budget, intervalS: 1.0);
        Ensure(Ids(read) is [var id] && id == ruleId, $"rule {Py.Repr(ruleId)} never read back alone: {Py.Repr(read is List<Dictionary<string, object?>> ? Ids(read) : read)}");
        return (List<Dictionary<string, object?>>)read!;

        static List<string?> Ids(object? read) => read is List<Dictionary<string, object?>> rules ? [.. rules.Select(r => (string?)r.GetValueOrDefault("ID"))] : [];
    }
}
