// Translated from behavioral/s3/check_replication_object_written_while_rule_disabled_stays_unreplicated.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.replication-object-written-while-rule-disabled-stays-unreplicated</summary>
[Category("AwsEvaluationSuite")]
public sealed class ReplicationObjectWrittenWhileRuleDisabledStaysUnreplicated
{
    private const string Check = "replication-object-written-while-rule-disabled-stays-unreplicated";
    private const string RuleId = "mirror-everything";

    /// <summary>
    /// An object written while its replication rule is disabled is not copied once it is re-enabled.
    /// Objects written before the pause and after the resume replicate; the paused one never does.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/disable-replication.html
    /// </summary>
    [Test]
    [DisplayName("s3.replication-object-written-while-rule-disabled-stays-unreplicated")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        const string part = "aws";
        var source = await VersionedBucket(ctx, s3, "sim2real-behav-srrs-");
        var dest = await VersionedBucket(ctx, s3, "sim2real-behav-srrd-");

        // The check creates an IAM role (and its inline policy) only to name it here; the cloud checks no role it doesn't have.
        var roleArn = ctx.RoleArn(FidelityContext.UniqueName("sim2real-behav-srr-"));

        var until = Deadline(ctx, 0.15, 30.0);
        while (true)
        {
            var error = await FidelityContext.CaptureError(() => Put(s3, source, roleArn, dest, part, "Enabled"));
            if (error is null)
            {
                break;
            }

            // A new role can be refused until IAM has propagated it; there is no read for that.
            if (error.Code != "InvalidRequest" || until.Passed)
            {
                throw error.Exception;
            }

            await ctx.Delay(TimeSpan.FromSeconds(2.0));
        }

        ctx.OnCleanup(() => Gone(() => s3.DeleteBucketReplicationAsync(new DeleteBucketReplicationRequest { BucketName = source }), "NoSuchBucket"));

        // fixed-wait: IAM propagation of the new role to the replication engine has no read to poll.
        await ctx.Delay(TimeSpan.FromSeconds(4.0));

        const string before = "before-pause.txt";
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = source, Key = before, ContentBody = "written while enabled\n" });
        var latency = await WaitCompleted(ctx, s3, source, dest, before);

        await Put(s3, source, roleArn, dest, part, "Disabled");
        var rules = await Rules(s3, source);
        Ensure(
            rules == $"[({Py.Repr(RuleId)}, 'Disabled')]",
            $"after disabling, the rules read {rules}");
        var paused = await WriteUntil(ctx, s3, source, dest, "paused", marked: false);

        await Put(s3, source, roleArn, dest, part, "Enabled");
        rules = await Rules(s3, source);
        Ensure(
            rules == $"[({Py.Repr(RuleId)}, 'Enabled')]",
            $"after re-enabling, the rules read {rules}");
        var resumed = await WriteUntil(ctx, s3, source, dest, "resumed", marked: true);
        await WaitCompleted(ctx, s3, source, dest, resumed);

        // The resumed object already crossed; hold the paused one's absence a while longer still.
        var window = FidelityTime.StartNew();
        var hold = TimeSpan.FromSeconds(Math.Max(10.0, 3.0 * latency));
        while (true)
        {
            var status = await Status(s3, source, paused);
            Ensure(
                status is null,
                "the object written while the rule was disabled now reports ReplicationStatus " +
                $"{Py.Repr(status)}");
            var error = await FidelityContext.CaptureError(() => s3.GetObjectMetadataAsync(dest, paused));
            if (error is null)
            {
                throw Fail("the object written while the rule was disabled appeared in the destination");
            }

            var code = S3Fidelity.HeadError(error).Code;
            Ensure(code == "404", $"reading the paused object at the destination answered {Py.Repr(code)}");
            if (window.Elapsed >= hold)
            {
                break;
            }

            await ctx.Delay(TimeSpan.FromSeconds(2.0));
        }

        var copied = new HashSet<string>();
        var request = new ListVersionsRequest { BucketName = dest };
        while (true)
        {
            var page = await s3.ListVersionsAsync(request);
            copied.UnionWith((page.Versions ?? []).Where(v => v.IsDeleteMarker != true).Select(v => v.Key));
            if (page.IsTruncated != true)
            {
                break;
            }

            request.KeyMarker = page.NextKeyMarker;
            request.VersionIdMarker = page.NextVersionIdMarker;
        }

        Ensure(
            copied.Contains(before) && copied.Contains(resumed) && !copied.Contains(paused),
            $"the destination holds [{string.Join(", ", copied.Order(StringComparer.Ordinal).Select(Py.Repr))}]; " +
            "expected the pre-pause and resumed objects and not the paused one");
    }

    private static Task Put(IAmazonS3 s3, string source, string roleArn, string dest, string part, string status) =>
        S3Fidelity.PutReplication(s3, source, roleArn, new ReplicationRule
        {
            Id = RuleId,
            Priority = 1,
            Status = new ReplicationRuleStatus(status),
            Filter = new ReplicationRuleFilter(),
            DeleteMarkerReplication = new DeleteMarkerReplication { Status = DeleteMarkerReplicationStatus.Disabled },
            Destination = new ReplicationDestination { BucketArn = $"arn:{part}:s3:::{dest}" },
        });

    /// <summary>The stored rules as Python's <c>[(r["ID"], r["Status"]) for r in rules]</c> shows them.</summary>
    private static async Task<string> Rules(IAmazonS3 s3, string source)
    {
        var rules = (await s3.GetBucketReplicationAsync(new GetBucketReplicationRequest { BucketName = source })).Configuration.Rules;
        return "[" + string.Join(", ", rules.Select(r => $"({Py.Repr(r.Id)}, {Py.Repr(r.Status?.Value)})")) + "]";
    }

    /// <summary><c>_deadline(ctx, share, floor)</c>: <c>max(floor, ctx.time_left() * share)</c> from now.</summary>
    private static Until Deadline(FidelityContext ctx, double share, double floor) =>
        new(FidelityTime.StartNew(), TimeSpan.FromSeconds(Math.Max(floor, ctx.TimeLeftSeconds * share)));

    private sealed record Until(FidelityStopwatch Clock, TimeSpan Limit)
    {
        public bool Passed => Clock.Elapsed > Limit;
    }

    private static async Task<string?> Status(IAmazonS3 s3, string bucket, string key) =>
        (await s3.GetObjectMetadataAsync(bucket, key)).ReplicationStatus?.Value;

    /// <summary>Seconds until <paramref name="key"/> reads COMPLETED at the source and is readable at <paramref name="dest"/>.</summary>
    private static async Task<double> WaitCompleted(FidelityContext ctx, IAmazonS3 s3, string source, string dest, string key)
    {
        var start = FidelityTime.StartNew();
        var until = Deadline(ctx, 0.3, 30.0);
        while (true)
        {
            var status = await Status(s3, source, key);
            if (status == "COMPLETED")
            {
                await s3.GetObjectMetadataAsync(dest, key);
                return start.Elapsed.TotalSeconds;
            }

            Ensure(status == "PENDING", $"{Py.Repr(key)} reports ReplicationStatus {Py.Repr(status)} at the source");
            Ensure(!until.Passed, $"{Py.Repr(key)} was still PENDING when the wait ran out");
            await ctx.Delay(TimeSpan.FromSeconds(2.0));
        }
    }

    /// <summary>
    /// Write <paramref name="stem"/>-N objects until one's ReplicationStatus presence equals
    /// <paramref name="marked"/>. A rule change takes effect on new writes after a short propagation;
    /// any earlier object that the previous rule still marked is waited to COMPLETED so no copy is left
    /// in flight.
    /// </summary>
    private static async Task<string> WriteUntil(FidelityContext ctx, IAmazonS3 s3, string source, string dest, string stem, bool marked)
    {
        var until = Deadline(ctx, 0.2, 20.0);
        for (var n = 0; n < 10; n++)
        {
            var key = $"{stem}-{n}.txt";
            await s3.PutObjectAsync(new PutObjectRequest { BucketName = source, Key = key, ContentBody = $"{stem} {n}\n" });
            var has = await Status(s3, source, key) is not null;
            if (has == marked)
            {
                return key;
            }

            if (has)
            {
                await WaitCompleted(ctx, s3, source, dest, key);
            }

            Ensure(!until.Passed, $"the rule change never reached new writes of {Py.Repr(stem)}");
            await ctx.Delay(TimeSpan.FromSeconds(2.0));
        }

        throw Fail($"ten writes of {Py.Repr(stem)} never saw the rule change take effect");
    }

    private static async Task<string> VersionedBucket(FidelityContext ctx, IAmazonS3 s3, string prefix)
    {
        var name = await S3Fidelity.CreateBucket(ctx, prefix);
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = name, TagSet = [new Tag { Key = "sim2real", Value = Check }] });
        await S3Fidelity.PutVersioning(s3, name, "Enabled");
        return name;
    }

    private static async Task Gone(Func<Task> undo, params string[] codes)
    {
        try
        {
            await undo();
        }
        catch (AmazonS3Exception ex) when (codes.Contains(ex.ErrorCode))
        {
        }
    }
}
