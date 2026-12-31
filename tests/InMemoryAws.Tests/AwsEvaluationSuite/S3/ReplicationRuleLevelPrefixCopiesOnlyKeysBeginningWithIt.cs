// Translated from behavioral/s3/check_replication_rule_level_prefix_copies_only_keys_beginning_with_it.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.replication-rule-level-prefix-copies-only-keys-beginning-with-it</summary>
[Category("AwsEvaluationSuite")]
public sealed class ReplicationRuleLevelPrefixCopiesOnlyKeysBeginningWithIt
{
    private const string Check = "replication-rule-level-prefix-copies-only-keys-beginning-with-it";
    private const string Prefix = "reports/";

    private static readonly (string Key, string Body)[] Copied =
    [
        ("reports/2024/summary.csv", "total,42\n"),
        ("reports/index.txt", "listing\n"),
    ];

    private static readonly (string Key, string Body)[] Kept =
    [
        ("drafts/reports/plan.csv", "plan\n"),
        ("Reports/upper.csv", "case\n"),
        ("report.csv", "near\n"),
    ];

    /// <summary>
    /// A V1 replication rule whose Prefix sits on the rule copies every new object whose key begins
    /// with it to the destination as a REPLICA, and leaves keys that do not begin with it uncopied.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_ReplicationRule.html
    /// </summary>
    [Test]
    [DisplayName("s3.replication-rule-level-prefix-copies-only-keys-beginning-with-it")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var source = await VersionedBucket(ctx, "sim2real-repsrc-");
        var dest = await VersionedBucket(ctx, "sim2real-repdst-");
        // The check creates an IAM role S3 can assume only to name it here; the cloud checks no role it doesn't have.
        var roleArn = ctx.RoleArn(FidelityContext.UniqueName("sim2real-s3copy-"));
        var rule = new ReplicationRule
        {
            Id = "copy-reports",
            Prefix = Prefix,
            Status = ReplicationRuleStatus.Enabled,
            Destination = new ReplicationDestination { BucketArn = $"arn:aws:s3:::{dest}" },
        };

        // A new role can be refused until IAM has propagated it; retry a bounded number of times.
        var stop = FidelityTime.StartNew();
        var budget = Budget(ctx, 90.0);
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var error = await FidelityContext.CaptureError(() => S3Fidelity.PutReplication(s3, source, roleArn, rule));
            if (error is null)
            {
                break;
            }

            if (error.Code is not ("InvalidRequest" or "AccessDenied") || attempt == 7 || stop.Elapsed > budget)
            {
                throw error.Exception;
            }

            await ctx.Delay(TimeSpan.FromSeconds(Math.Min(2.0 * Math.Pow(2, attempt), 15.0)));
        }

        // fixed-wait: IAM role propagation exposes no condition to poll, and replication assumes the
        // role only once objects arrive, so it gets a short head start before the first write.
        await ctx.Delay(TimeSpan.FromSeconds(15));
        var stored = (await s3.GetBucketReplicationAsync(new GetBucketReplicationRequest { BucketName = source })).Configuration.Rules[0];
        Ensure(
            stored.Prefix == Prefix && stored.Filter is null,
            $"GetBucketReplication returned rule {{'ID': {Py.Repr(stored.Id)}, 'Prefix': {Py.Repr(stored.Prefix)}, " +
            $"'Filter': {(stored.Filter is null ? "absent" : "present")}}}, expected the rule-level Prefix {Py.Repr(Prefix)}");
        foreach (var (key, body) in Copied.Concat(Kept))
        {
            await s3.PutObjectAsync(new PutObjectRequest { BucketName = source, Key = key, ContentBody = body });
        }

        var started = FidelityTime.StartNew();
        var waitBudget = Budget(ctx, 600.0);
        var pending = Copied.ToDictionary(c => c.Key, _ => (string?)null);
        while (true)
        {
            foreach (var key in pending.Where(p => p.Value != "COMPLETED").Select(p => p.Key).ToList())
            {
                pending[key] = (await s3.GetObjectMetadataAsync(source, key)).ReplicationStatus?.Value;
            }

            if (pending.Values.All(v => v == "COMPLETED") || started.Elapsed > waitBudget)
            {
                break;
            }

            await ctx.Delay(TimeSpan.FromSeconds(2.0));
        }

        var latency = started.Elapsed.TotalSeconds;
        Ensure(
            pending.Values.All(v => v == "COMPLETED"),
            $"source replication status of the matching keys: {{{string.Join(", ", pending.Select(p => $"{Py.Repr(p.Key)}: {Py.Repr(p.Value)}"))}}}, expected COMPLETED");

        // Read once the matching keys have replicated, so a target that queues every key shows it.
        foreach (var (key, _) in Kept)
        {
            var status = (await s3.GetObjectMetadataAsync(source, key)).ReplicationStatus?.Value;
            Ensure(
                status is null,
                $"{Py.Repr(key)} does not begin with {Py.Repr(Prefix)} but its source copy reports " +
                $"replication status {Py.Repr(status)}");
        }

        foreach (var (key, body) in Copied)
        {
            using var replica = await s3.GetObjectAsync(dest, key);
            Ensure(
                replica.ReplicationStatus?.Value == "REPLICA",
                $"destination copy of {Py.Repr(key)} reports status {Py.Repr(replica.ReplicationStatus?.Value)}");
            var got = Encoding.UTF8.GetString(await S3Fidelity.ReadBody(replica));
            Ensure(got == body, $"destination copy of {Py.Repr(key)} holds {Py.Repr(got)}, expected {Py.Repr(body)}");
        }

        var window = Math.Max(10.0, 3.0 * latency);
        var hold = TimeSpan.FromSeconds(Math.Min(window, Budget(ctx, window).TotalSeconds));
        var holdClock = FidelityTime.StartNew();
        var copiedKeys = Copied.Select(c => c.Key).Order(StringComparer.Ordinal).ToList();
        var seen = await DestKeys(s3, dest);
        while (holdClock.Elapsed < hold && seen.All(copiedKeys.Contains))
        {
            await ctx.Delay(TimeSpan.FromSeconds(2.0));
            seen = await DestKeys(s3, dest);
        }

        Ensure(
            seen.SequenceEqual(copiedKeys),
            $"the destination lists [{string.Join(", ", seen.Select(Py.Repr))}]; only the keys beginning with {Py.Repr(Prefix)} belong there");
    }

    /// <summary><c>_budget(ctx, cap)</c>: at most <paramref name="cap"/>, never past the budget, floor 5 s.</summary>
    private static TimeSpan Budget(FidelityContext ctx, double cap) =>
        TimeSpan.FromSeconds(Math.Max(5.0, Math.Min(cap, ctx.TimeLeftSeconds - 45.0)));

    private static async Task<List<string>> DestKeys(IAmazonS3 s3, string dest) =>
        [.. (await S3CoreFidelity.ListAllKeys(s3, dest)).Order(StringComparer.Ordinal)];

    /// <summary><c>_versioned_bucket(ctx, s3, prefix)</c>: tagged with the check, versioning enabled.</summary>
    private static async Task<string> VersionedBucket(FidelityContext ctx, string prefix)
    {
        var name = await S3Fidelity.CreateBucket(ctx, prefix);
        await ctx.S3.PutBucketTaggingAsync(new PutBucketTaggingRequest
        {
            BucketName = name,
            TagSet = [new Tag { Key = "sim2real", Value = Check }],
        });
        await ctx.S3.PutBucketVersioningAsync(new PutBucketVersioningRequest
        {
            BucketName = name,
            VersioningConfig = new S3BucketVersioningConfig { Status = VersionStatus.Enabled },
        });
        return name;
    }
}
