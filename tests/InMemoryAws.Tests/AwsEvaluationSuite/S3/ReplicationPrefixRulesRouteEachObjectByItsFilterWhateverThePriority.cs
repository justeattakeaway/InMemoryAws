// Translated from behavioral/s3/check_replication_prefix_rules_route_each_object_by_its_filter_whatever_the_priority.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.replication-prefix-rules-route-each-object-by-its-filter-whatever-the-priority</summary>
[Category("AwsEvaluationSuite")]
public sealed class ReplicationPrefixRulesRouteEachObjectByItsFilterWhateverThePriority
{
    private const string Check = "replication-prefix-rules-route-each-object-by-its-filter-whatever-the-priority";

    /// <summary>
    /// Two replication rules whose prefix filters select disjoint keys each copy only their own keys
    /// to their own destination, and swapping the rules' Priority values changes nothing.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/replication-add-config.html
    /// </summary>
    [Test]
    [DisplayName("s3.replication-prefix-rules-route-each-object-by-its-filter-whatever-the-priority")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    [KnownFidelityGap(FidelityGap.EmulatorBudget, "each of its two rounds holds an absence window of at least 10 s and refuses to start one with less than 45 s to spare beyond it, so the second round finds about 50 s left under the runner's 60-second emulator budget and fails against any emulator")]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;

        // sts:GetCallerIdentity only gives the partition: the caller is the account's root user.
        var partition = ctx.CallerArn.Split(':')[1];

        // The check creates an IAM role (and its inline policy) only to name it here; the cloud checks no role it doesn't have.
        var roleArn = ctx.RoleArn(FidelityContext.UniqueName("sim2real-rprio-role-"));
        var source = await VersionedBucket(ctx, s3, "sim2real-rprio-src-");
        var east = await VersionedBucket(ctx, s3, "sim2real-rprio-east-");
        var west = await VersionedBucket(ctx, s3, "sim2real-rprio-west-");

        // _role_usable(ctx, role_arn, source) assumes the role (STS) only to wait out IAM propagation
        // before the first write; with no such role there is nothing to wait for.
        var eastArn = $"arn:{partition}:s3:::{east}";
        var westArn = $"arn:{partition}:s3:::{west}";

        foreach (var (eastPriority, westPriority, roundName) in new[] { (1, 2, "first"), (2, 1, "second") })
        {
            await S3Fidelity.PutReplication(s3, source, roleArn, Rules(eastArn, westArn, eastPriority, westPriority));
            if (roundName == "first")
            {
                ctx.OnCleanup(() => Teardown(() => s3.DeleteBucketReplicationAsync(new DeleteBucketReplicationRequest { BucketName = source }), "NoSuchBucket"));
            }

            var stored = (await s3.GetBucketReplicationAsync(new GetBucketReplicationRequest { BucketName = source })).Configuration.Rules;
            var priorities = stored.ToDictionary(r => r.Id, r => r.Priority);
            Ensure(
                priorities.Count == 2 && priorities.GetValueOrDefault("east-feed") == eastPriority && priorities.GetValueOrDefault("west-feed") == westPriority,
                $"stored priorities are {{{string.Join(", ", priorities.Select(p => $"{Py.Repr(p.Key)}: {p.Value}"))}}}");
            var written = new List<(string Key, string Home, string Other, string Body, FidelityStopwatch PutAt)>();
            foreach (var (prefix, home, other) in new[] { ("east/", east, west), ("west/", west, east) })
            {
                var key = $"{prefix}{roundName}.txt";
                var body = $"{roundName} write under {prefix}";
                await s3.PutObjectAsync(new PutObjectRequest { BucketName = source, Key = key, ContentBody = body });
                written.Add((key, home, other, body, FidelityTime.StartNew()));
            }

            var latency = 0.0;
            foreach (var (key, home, _, body, putAt) in written)
            {
                latency = Math.Max(latency, await CopiedHome(ctx, s3, source, key, home, body, putAt));
            }

            await NeverInOther(ctx, s3, written.Select(w => (w.Key, w.Other)).ToList(), latency);
        }

        var eastKeys = await Keys(s3, east);
        var westKeys = await Keys(s3, west);
        Ensure(eastKeys.SequenceEqual(["east/first.txt", "east/second.txt"]), $"east destination holds {ReprList(eastKeys)}");
        Ensure(westKeys.SequenceEqual(["west/first.txt", "west/second.txt"]), $"west destination holds {ReprList(westKeys)}");
    }

    private static string ReprList(IEnumerable<string> keys) => "[" + string.Join(", ", keys.Select(Py.Repr)) + "]";

    private static ReplicationRule[] Rules(string eastArn, string westArn, int eastPriority, int westPriority) =>
    [
        new ReplicationRule
        {
            Id = "east-feed",
            Status = ReplicationRuleStatus.Enabled,
            Priority = eastPriority,
            Filter = new ReplicationRuleFilter { Prefix = "east/" },
            DeleteMarkerReplication = new DeleteMarkerReplication { Status = DeleteMarkerReplicationStatus.Disabled },
            Destination = new ReplicationDestination { BucketArn = eastArn },
        },
        new ReplicationRule
        {
            Id = "west-feed",
            Status = ReplicationRuleStatus.Enabled,
            Priority = westPriority,
            Filter = new ReplicationRuleFilter { Prefix = "west/" },
            DeleteMarkerReplication = new DeleteMarkerReplication { Status = DeleteMarkerReplicationStatus.Disabled },
            Destination = new ReplicationDestination { BucketArn = westArn },
        },
    ];

    /// <summary>Seconds a wait may take: at most <paramref name="cap"/>, never past the check's own budget, floor 5 s.</summary>
    private static double WaitBudget(FidelityContext ctx, double cap) => Math.Max(5.0, Math.Min(cap, ctx.TimeLeftSeconds - 45.0));

    /// <summary>Call <paramref name="probe"/> until <paramref name="done"/> holds; raise naming <paramref name="what"/> when the budget runs out.</summary>
    private static async Task<T> Poll<T>(FidelityContext ctx, Func<Task<T>> probe, Func<T, bool> done, double budgetSeconds, string what)
    {
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var last = await probe();
            if (done(last))
            {
                return last;
            }

            if (clock.Elapsed.TotalSeconds > budgetSeconds)
            {
                throw Fail($"{what} did not happen within {budgetSeconds:F0}s; last read {Py.Repr(last?.ToString())}");
            }

            await ctx.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>HeadObject, or null for a 404.</summary>
    private static async Task<GetObjectMetadataResponse?> HeadStatus(IAmazonS3 s3, string bucket, string key)
    {
        var (head, error) = await FidelityContext.Capture(() => s3.GetObjectMetadataAsync(bucket, key));
        if (error is not null)
        {
            if (S3Fidelity.HeadError(error).Code == "404")
            {
                return null;
            }

            throw error.Exception;
        }

        return head;
    }

    private static async Task<List<string>> Keys(IAmazonS3 s3, string bucket) =>
        [.. (await S3CoreFidelity.ListAllKeys(s3, bucket)).Order(StringComparer.Ordinal)];

    /// <summary><paramref name="key"/> completes replication and lands byte-identical in <paramref name="home"/>; returns seconds since put.</summary>
    private static async Task<double> CopiedHome(FidelityContext ctx, IAmazonS3 s3, string source, string key, string home, string body, FidelityStopwatch putAt)
    {
        var budget = WaitBudget(ctx, 400.0);
        var origin = await Poll(
            ctx,
            async () => (await s3.GetObjectMetadataAsync(source, key)).ReplicationStatus?.Value,
            s => s is "COMPLETED" or "FAILED",
            budget,
            $"replication of {Py.Repr(key)}");
        Ensure(origin == "COMPLETED", $"{Py.Repr(key)} ended with ReplicationStatus {Py.Repr(origin)}");
        var copy = (await Poll(
            ctx,
            () => HeadStatus(s3, home, key),
            h => h is not null,
            budget,
            $"{Py.Repr(key)} appearing in the destination its prefix rule names"))!;
        var latency = putAt.Elapsed.TotalSeconds;
        Ensure(
            copy.ReplicationStatus?.Value == "REPLICA",
            $"{Py.Repr(key)} in its destination is marked {Py.Repr(copy.ReplicationStatus?.Value)}");
        var got = Encoding.UTF8.GetString(await S3Fidelity.GetBytes(s3, home, key));
        Ensure(got == body, $"{Py.Repr(key)} replica bytes {Py.Repr(got)} differ from {Py.Repr(body)}");
        return latency;
    }

    /// <summary>Each key stays out of the other rule's destination for at least 3x the measured copy latency.</summary>
    private static async Task NeverInOther(FidelityContext ctx, IAmazonS3 s3, List<(string Key, string Other)> strays, double latency)
    {
        // Absence window: three times the latency this round's own copies took on the same rules, so a
        // second copy to the wrong destination that lags the right one is still seen.
        var window = Math.Max(10.0, 3.0 * latency);
        var left = ctx.TimeLeftSeconds;
        if (left - 45.0 < window)
        {
            throw Fail($"{left:F0}s left cannot hold the {window:F0}s absence window");
        }

        var clock = FidelityTime.StartNew();
        var pause = window / 5.0;
        while (true)
        {
            foreach (var (key, other) in strays)
            {
                var listed = await Keys(s3, other);
                Ensure(!listed.Contains(key), $"{Py.Repr(key)} was also copied to the other destination: {ReprList(listed)}");
                var stray = await HeadStatus(s3, other, key);
                Ensure(stray is null, $"{Py.Repr(key)} is readable in the other destination");
            }

            if (clock.Elapsed.TotalSeconds > window)
            {
                return;
            }

            await ctx.Delay(TimeSpan.FromSeconds(pause));
        }
    }

    /// <summary>Create a tagged, versioning-enabled bucket in the check's Region and register its delete.</summary>
    private static async Task<string> VersionedBucket(FidelityContext ctx, IAmazonS3 s3, string prefix)
    {
        var name = await S3Fidelity.CreateBucket(ctx, prefix);
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = name, TagSet = [new Tag { Key = "sim2real", Value = Check }] });
        await S3Fidelity.PutVersioning(s3, name, "Enabled");
        return name;
    }

    private static async Task Teardown(Func<Task> undo, params string[] notFound)
    {
        try
        {
            await undo();
        }
        catch (AmazonS3Exception ex) when (notFound.Contains(ex.ErrorCode))
        {
        }
    }
}
