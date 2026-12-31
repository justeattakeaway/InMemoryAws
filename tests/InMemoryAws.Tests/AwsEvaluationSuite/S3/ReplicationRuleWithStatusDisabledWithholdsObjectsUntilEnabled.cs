// Translated from behavioral/s3/check_replication_rule_with_status_disabled_withholds_objects_until_enabled.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.replication-rule-with-status-disabled-withholds-objects-until-enabled</summary>
[Category("AwsEvaluationSuite")]
public sealed class ReplicationRuleWithStatusDisabledWithholdsObjectsUntilEnabled
{
    private const string Check = "replication-rule-with-status-disabled-withholds-objects-until-enabled";
    private const string Live = "live/";
    private const string Held = "held/";

    // Same-Region replication of a small object usually lands in seconds; S3 documents no upper bound.
    private const double LandingWaitSeconds = 600.0;

    /// <summary>
    /// A replication rule whose Status is Disabled copies nothing while an Enabled rule beside it
    /// replicates; switching the same rule to Enabled makes a new object under its prefix replicate.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/replication-add-config.html
    /// </summary>
    [Test]
    [DisplayName("s3.replication-rule-with-status-disabled-withholds-objects-until-enabled")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        // The check creates an IAM role S3 can assume only to name it here; the cloud checks no role it doesn't have.
        var roleArn = ctx.RoleArn(FidelityContext.UniqueName("sim2real-srr-role-"));
        var dest = await Bucket(ctx, "sim2real-srr-dst-");
        var source = await Bucket(ctx, "sim2real-srr-src-");

        await PutConfig(ctx, s3, source, roleArn, Config(dest, ReplicationRuleStatus.Disabled));
        var rules = (await s3.GetBucketReplicationAsync(new GetBucketReplicationRequest { BucketName = source })).Configuration.Rules;
        var statuses = rules.ToDictionary(r => r.Id, r => r.Status?.Value);
        Ensure(
            statuses.Count == 2 && statuses.GetValueOrDefault("live-rule") == "Enabled" && statuses.GetValueOrDefault("held-rule") == "Disabled",
            $"GetBucketReplication reports rule statuses {{{string.Join(", ", statuses.Select(s => $"{Py.Repr(s.Key)}: {Py.Repr(s.Value)}"))}}}");

        const string liveBody = "live-object-payload";
        const string heldBody = "held-object-payload";
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = source, Key = $"{Live}one.txt", ContentBody = liveBody });
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = source, Key = $"{Held}one.txt", ContentBody = heldBody });
        var started = FidelityTime.StartNew();
        await Replicated(ctx, s3, source, $"{Live}one.txt");
        var latency = started.Elapsed.TotalSeconds;
        var copy = Encoding.UTF8.GetString(await S3Fidelity.GetBytes(s3, dest, $"{Live}one.txt"));
        Ensure(copy == liveBody, $"the replica under {Py.Repr(Live)} holds {Py.Repr(copy)}, expected {Py.Repr(liveBody)}");
        var heldHead = await s3.GetObjectMetadataAsync(source, $"{Held}one.txt");
        Ensure(
            heldHead.ReplicationStatus is null,
            "an object matched only by the disabled rule reports ReplicationStatus " +
            $"{Py.Repr(heldHead.ReplicationStatus?.Value)}; S3 sets none for an object no enabled rule selects");

        // Absence is held for three times the enabled rule's measured latency on the same buckets.
        var window = TimeSpan.FromSeconds(Math.Max(10.0, 3.0 * latency));
        var clock = FidelityTime.StartNew();
        var seen = await DestKeys(s3, dest, Held);
        while (seen.Count == 0 && clock.Elapsed < window)
        {
            await ctx.Delay(TimeSpan.FromSeconds(2.0));
            seen = await DestKeys(s3, dest, Held);
        }

        Ensure(seen.Count == 0, $"the disabled rule still delivered [{string.Join(", ", seen.Select(Py.Repr))}] to the destination");

        await S3Fidelity.PutReplication(s3, source, roleArn, Config(dest, ReplicationRuleStatus.Enabled));
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = source, Key = $"{Held}two.txt", ContentBody = heldBody });
        await Replicated(ctx, s3, source, $"{Held}two.txt");
        copy = Encoding.UTF8.GetString(await S3Fidelity.GetBytes(s3, dest, $"{Held}two.txt"));
        Ensure(copy == heldBody, $"once enabled, the rule's replica holds {Py.Repr(copy)}, expected {Py.Repr(heldBody)}");
    }

    private static ReplicationRule[] Config(string dest, ReplicationRuleStatus heldStatus)
    {
        ReplicationRule Rule(string ruleId, string prefix, ReplicationRuleStatus status, int priority) => new()
        {
            Id = ruleId,
            Status = status,
            Priority = priority,
            Filter = new ReplicationRuleFilter { Prefix = prefix },
            DeleteMarkerReplication = new DeleteMarkerReplication { Status = DeleteMarkerReplicationStatus.Disabled },
            Destination = new ReplicationDestination { BucketArn = $"arn:aws:s3:::{dest}" },
        };

        return [Rule("live-rule", Live, ReplicationRuleStatus.Enabled, 1), Rule("held-rule", Held, heldStatus, 2)];
    }

    /// <summary><c>_put_config(ctx, s3, source, config)</c>: PutBucketReplication, retried while a new role becomes usable.</summary>
    private static async Task PutConfig(FidelityContext ctx, IAmazonS3 s3, string source, string roleArn, ReplicationRule[] rules)
    {
        var deadline = TimeSpan.FromSeconds(Math.Max(15.0, Math.Min(120.0, ctx.TimeLeftSeconds - 60.0)));
        var clock = FidelityTime.StartNew();
        var delay = 1.0;
        for (var i = 0; i < 10; i++)
        {
            var error = await FidelityContext.CaptureError(() => S3Fidelity.PutReplication(s3, source, roleArn, rules));
            if (error is null)
            {
                return;
            }

            if (error.Code != "InvalidRequest" || clock.Elapsed > deadline)
            {
                throw error.Exception;
            }

            await ctx.Delay(TimeSpan.FromSeconds(delay));
            delay = Math.Min(delay * 2, 16.0);
        }

        throw Fail("PutBucketReplication never accepted the replication role");
    }

    /// <summary><c>_replicated(ctx, s3, source, key)</c>: polls until COMPLETED; FAILED raises at once.</summary>
    private static async Task Replicated(FidelityContext ctx, IAmazonS3 s3, string source, string key)
    {
        var deadline = TimeSpan.FromSeconds(Math.Max(30.0, Math.Min(LandingWaitSeconds, ctx.TimeLeftSeconds - 90.0)));
        var clock = FidelityTime.StartNew();
        var status = (await s3.GetObjectMetadataAsync(source, key)).ReplicationStatus?.Value;
        while (status != "COMPLETED")
        {
            Ensure(status != "FAILED", $"replication of {Py.Repr(key)} reported FAILED");
            if (clock.Elapsed > deadline)
            {
                throw Fail($"{Py.Repr(key)} never reached ReplicationStatus COMPLETED; last {Py.Repr(status)}");
            }

            await ctx.Delay(TimeSpan.FromSeconds(2.0));
            status = (await s3.GetObjectMetadataAsync(source, key)).ReplicationStatus?.Value;
        }
    }

    /// <summary><c>_dest_keys(s3, dest, prefix)</c>: the keys of every (non-marker) version under the prefix.</summary>
    private static async Task<List<string>> DestKeys(IAmazonS3 s3, string dest, string prefix)
    {
        var listing = await s3.ListVersionsAsync(new ListVersionsRequest { BucketName = dest, Prefix = prefix });
        return [.. (listing.Versions ?? []).Where(v => v.IsDeleteMarker != true).Select(v => v.Key)];
    }

    /// <summary><c>_bucket(ctx, s3, name)</c>: tagged with the check, versioning enabled.</summary>
    private static async Task<string> Bucket(FidelityContext ctx, string prefix)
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
