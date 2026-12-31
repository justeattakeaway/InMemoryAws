// Translated from behavioral/s3/check_replication_prefix_filter_matches_keys_by_leading_characters_not_folders.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.replication-prefix-filter-matches-keys-by-leading-characters-not-folders</summary>
[Category("AwsEvaluationSuite")]
public sealed class ReplicationPrefixFilterMatchesKeysByLeadingCharactersNotFolders
{
    private const string Check = "replication-prefix-filter-matches-keys-by-leading-characters-not-folders";
    private const string FolderPrefix = "ledger/";
    private const string BarePrefix = "media";

    /// <summary>
    /// A replication prefix filter selects keys by their leading characters: 'ledger/' takes only
    /// keys inside that folder, while 'media' also takes 'media-raw/...' and 'mediakit.txt'.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/replication-add-config.html
    /// </summary>
    [Test]
    [DisplayName("s3.replication-prefix-filter-matches-keys-by-leading-characters-not-folders")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;

        // The check creates an IAM role (and its inline policy) only to name it here; the cloud checks no role it doesn't have.
        var roleArn = ctx.RoleArn(FidelityContext.UniqueName("sim2real-repl-role-"));
        var dest = await NewBucket(ctx, s3, "sim2real-replpfx-dst-");
        var source = await NewBucket(ctx, s3, "sim2real-replpfx-src-");

        ReplicationRule Rule(string ruleId, int priority, string prefix) => new()
        {
            Id = ruleId,
            Status = ReplicationRuleStatus.Enabled,
            Priority = priority,
            Filter = new ReplicationRuleFilter { Prefix = prefix },
            DeleteMarkerReplication = new DeleteMarkerReplication { Status = DeleteMarkerReplicationStatus.Disabled },
            Destination = new ReplicationDestination { BucketArn = $"arn:aws:s3:::{dest}" },
        };

        await ApplyReplication(ctx, () => S3Fidelity.PutReplication(
            s3, source, roleArn, Rule("folder-only", 2, FolderPrefix), Rule("bare-prefix", 1, BarePrefix)));
        ctx.OnCleanup(() => s3.DeleteBucketReplicationAsync(new DeleteBucketReplicationRequest { BucketName = source }));
        var stored = (await s3.GetBucketReplicationAsync(new GetBucketReplicationRequest { BucketName = source })).Configuration.Rules;
        Ensure(
            stored.Select(r => (r.Id, r.Filter?.Prefix)).Order().SequenceEqual([("bare-prefix", BarePrefix), ("folder-only", FolderPrefix)]),
            $"GetBucketReplication returned rules [{string.Join(", ", stored.Select(r => $"({Py.Repr(r.Id)}, {{'Prefix': {Py.Repr(r.Filter?.Prefix)}}})"))}]");

        // fixed-wait: a new role's inline policy takes effect for S3's replication with no signal to poll
        await ctx.Delay(TimeSpan.FromSeconds(10.0));

        const string outside = "ledger-archive/q1.csv";
        string[] selected = ["ledger/q1.csv", "media/cover.png", "media-raw/cover.png", "mediakit.txt"];
        var bodies = new[] { outside }.Concat(selected).ToDictionary(key => key, key => $"payload for {key}");
        foreach (var key in new[] { outside }.Concat(selected))
        {
            await s3.PutObjectAsync(new PutObjectRequest { BucketName = source, Key = key, ContentBody = bodies[key] });
        }

        await WaitReplicated(ctx, s3, source, dest, selected);
        foreach (var key in selected)
        {
            using var replica = await s3.GetObjectAsync(dest, key);
            Ensure(
                replica.ReplicationStatus?.Value == "REPLICA",
                $"the destination copy of {Py.Repr(key)} reports ReplicationStatus " +
                $"{Py.Repr(replica.ReplicationStatus?.Value)}, expected 'REPLICA'");
            Ensure(
                Encoding.UTF8.GetString(await S3Fidelity.ReadBody(replica)) == bodies[key],
                $"the replica of {Py.Repr(key)} has other bytes");
        }

        var status = await Status(s3, source, outside);
        Ensure(
            status is null,
            $"{Py.Repr(outside)} sits outside the 'ledger/' folder and matches no rule, yet reports " +
            $"ReplicationStatus {Py.Repr(status)}");
        Ensure(
            await Missing(s3, dest, outside),
            $"{Py.Repr(outside)} was copied to the destination although no rule selects it");
        var listed = (await S3CoreFidelity.ListAllKeys(s3, dest)).Order(StringComparer.Ordinal).ToList();
        var want = selected.Order(StringComparer.Ordinal).ToList();
        Ensure(
            listed.SequenceEqual(want),
            $"the destination lists [{string.Join(", ", listed.Select(Py.Repr))}]; expected exactly the selected keys " +
            $"[{string.Join(", ", want.Select(Py.Repr))}]");
    }

    /// <summary>Seconds a wait may take: the check's budget less <paramref name="reserveSeconds"/>, never below <paramref name="floorSeconds"/>.</summary>
    private static double Remaining(FidelityContext ctx, double reserveSeconds, double floorSeconds = 20.0) =>
        Math.Max(floorSeconds, ctx.TimeLeftSeconds - reserveSeconds);

    /// <summary>The ReplicationStatus HeadObject reports for <paramref name="key"/> (null when S3 sets none).</summary>
    private static async Task<string?> Status(IAmazonS3 s3, string bucket, string key) =>
        (await s3.GetObjectMetadataAsync(bucket, key)).ReplicationStatus?.Value;

    /// <summary>True when HeadObject answers 404 for <paramref name="key"/>.</summary>
    private static async Task<bool> Missing(IAmazonS3 s3, string bucket, string key)
    {
        var error = await FidelityContext.CaptureError(() => s3.GetObjectMetadataAsync(bucket, key));
        if (error is null)
        {
            return false;
        }

        if (S3Fidelity.HeadError(error).Code == "404")
        {
            return true;
        }

        throw error.Exception;
    }

    /// <summary>Poll until every key reads COMPLETED at the source and exists in the destination.</summary>
    private static async Task WaitReplicated(FidelityContext ctx, IAmazonS3 s3, string source, string dest, IReadOnlyList<string> keys)
    {
        var deadline = Remaining(ctx, 90.0);
        var clock = FidelityTime.StartNew();
        var pending = keys.ToList();
        var seen = new Dictionary<string, string?>();
        while (pending.Count > 0)
        {
            foreach (var key in pending.ToList())
            {
                seen[key] = await Status(s3, source, key);
                if (seen[key] == "COMPLETED" && !await Missing(s3, dest, key))
                {
                    pending.Remove(key);
                }
            }

            if (pending.Count == 0)
            {
                return;
            }

            if (clock.Elapsed.TotalSeconds > deadline)
            {
                throw Fail(
                    $"{pending.Count} selected object(s) never finished replicating; last source " +
                    $"statuses [{string.Join(", ", pending.Select(k => $"({Py.Repr(k)}, {Py.Repr(seen[k])})"))}]");
            }

            await ctx.Delay(TimeSpan.FromSeconds(2.0));
        }
    }

    /// <summary>A versioned, tagged bucket whose teardown drains every version first.</summary>
    private static async Task<string> NewBucket(FidelityContext ctx, IAmazonS3 s3, string prefix)
    {
        var name = await S3Fidelity.CreateBucket(ctx, prefix);
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = name, TagSet = [new Tag { Key = "sim2real", Value = Check }] });
        await S3Fidelity.PutVersioning(s3, name, "Enabled");
        return name;
    }

    /// <summary>PutBucketReplication, retried while a just-created role is not yet accepted.</summary>
    private static async Task ApplyReplication(FidelityContext ctx, Func<Task> put)
    {
        var deadline = Remaining(ctx, 200.0);
        var clock = FidelityTime.StartNew();
        for (var attempt = 0; attempt < 10; attempt++)
        {
            var error = await FidelityContext.CaptureError(put);
            if (error is null)
            {
                return;
            }

            if (error.Code != "InvalidArgument" || attempt == 9 || clock.Elapsed.TotalSeconds > deadline)
            {
                throw error.Exception;
            }

            await ctx.Delay(TimeSpan.FromSeconds(Math.Min(2.0 * (attempt + 1), 10.0)));
        }
    }
}
