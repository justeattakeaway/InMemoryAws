// Translated from behavioral/s3/check_object_lock_replication_with_get_wildcard_role_carries_legal_hold_to_replica.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.object-lock-replication-with-get-wildcard-role-carries-legal-hold-to-replica</summary>
[Category("AwsEvaluationSuite")]
public sealed class ObjectLockReplicationWithGetWildcardRoleCarriesLegalHoldToReplica
{
    private const string Check = "object-lock-replication-with-get-wildcard-role-carries-legal-hold-to-replica";

    // Live replication without S3 RTC carries no time bound; 15 minutes is the RTC target.
    private const double ReplicationBudgetSeconds = 900;

    /// <summary>
    /// Between Object Lock buckets, a replication role granted s3:Get* on the source replicates a
    /// legal-held object: the replica keeps its version id, bytes and an ON legal hold, and an object
    /// without a hold replicates with none.
    /// </summary>
    [Test]
    [DisplayName("s3.object-lock-replication-with-get-wildcard-role-carries-legal-hold-to-replica")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;

        // The check creates an IAM role S3 can assume (granted s3:Get* on the source) only to name it
        // here; the cloud checks no role it doesn't have, so the role can always read the source.
        var roleArn = ctx.RoleArn(FidelityContext.UniqueName("sim2real-olrep-role-"));
        var dest = await LockBucket(ctx, "sim2real-olrep-dst-");
        var source = await LockBucket(ctx, "sim2real-olrep-src-");

        await PutReplication(ctx, s3, source, roleArn, new ReplicationRule
        {
            Id = "all",
            Priority = 1,
            Status = ReplicationRuleStatus.Enabled,
            Filter = new ReplicationRuleFilter(),
            DeleteMarkerReplication = new DeleteMarkerReplication { Status = DeleteMarkerReplicationStatus.Disabled },
            Destination = new ReplicationDestination { BucketArn = $"arn:aws:s3:::{dest}" },
        });

        var held = await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = source,
            Key = "held.txt",
            InputStream = new MemoryStream(Encoding.UTF8.GetBytes("held record\n")),
            ObjectLockLegalHoldStatus = ObjectLockLegalHoldStatus.On,
        });
        var free = await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = source,
            Key = "free.txt",
            InputStream = new MemoryStream(Encoding.UTF8.GetBytes("free record\n")),
        });

        foreach (var (key, put) in new[] { ("held.txt", held), ("free.txt", free) })
        {
            await Replicated(ctx, s3, source, key);
            var replica = await s3.GetObjectMetadataAsync(dest, key);
            Ensure(
                replica.ReplicationStatus?.Value == "REPLICA",
                $"destination {Py.Repr(key)} reads ReplicationStatus {Py.Repr(replica.ReplicationStatus?.Value)}");
            Ensure(
                replica.VersionId == put.VersionId,
                $"destination {Py.Repr(key)} has a version id other than the source's");
        }

        var hold = (await s3.GetObjectLegalHoldAsync(new GetObjectLegalHoldRequest { BucketName = dest, Key = "held.txt" })).LegalHold.Status?.Value;
        Ensure(hold == "ON", $"the replica's legal hold is {Py.Repr(hold)}, expected ON as on the source");
        var body = await S3Fidelity.GetBytes(s3, dest, "held.txt");
        Ensure(body.AsSpan().SequenceEqual("held record\n"u8), $"the replica holds {Py.Repr(Encoding.UTF8.GetString(body))}");

        var freeHead = await s3.GetObjectMetadataAsync(dest, "free.txt");
        Ensure(
            (freeHead.ObjectLockLegalHoldStatus?.Value ?? "OFF") == "OFF",
            $"the replica of an unheld object reads legal hold {Py.Repr(freeHead.ObjectLockLegalHoldStatus?.Value)}");
    }

    /// <summary>A wait bound: <paramref name="capSeconds"/> within the time left less a margin, never below a floor.</summary>
    private static TimeSpan WaitLeft(FidelityContext ctx, double capSeconds) =>
        TimeSpan.FromSeconds(Math.Max(20.0, Math.Min(capSeconds, ctx.TimeLeftSeconds - 45.0)));

    private static async Task<string> LockBucket(FidelityContext ctx, string prefix)
    {
        var name = await S3Fidelity.CreateObjectLockBucket(ctx, prefix);
        await ctx.S3.PutBucketTaggingAsync(new PutBucketTaggingRequest
        {
            BucketName = name,
            TagSet = [new Tag { Key = "sim2real", Value = Check }],
        });
        return name;
    }

    /// <summary>PutBucketReplication, retried only while a new role still reads as invalid.</summary>
    private static async Task PutReplication(FidelityContext ctx, IAmazonS3 s3, string source, string role, ReplicationRule rule)
    {
        var deadline = FidelityTime.StartNew();
        var limit = WaitLeft(ctx, 90.0);
        var delay = 1.0;
        for (var i = 0; i < 10; i++)
        {
            var error = await FidelityContext.CaptureError(() => S3Fidelity.PutReplication(s3, source, role, rule));
            if (error is null)
            {
                return;
            }

            if (error.Code != "InvalidRequest" || deadline.Elapsed > limit)
            {
                throw error.Exception;
            }

            await ctx.Delay(TimeSpan.FromSeconds(delay));
            delay = Math.Min(delay * 2, 8.0);
        }

        await S3Fidelity.PutReplication(s3, source, role, rule);
    }

    /// <summary>HeadObject on the source until replication of <paramref name="key"/> reads COMPLETED; raises at the deadline.</summary>
    private static async Task Replicated(FidelityContext ctx, IAmazonS3 s3, string bucket, string key)
    {
        var clock = FidelityTime.StartNew();
        var limit = WaitLeft(ctx, ReplicationBudgetSeconds);
        while (true)
        {
            var head = await s3.GetObjectMetadataAsync(bucket, key);
            if (head.ReplicationStatus?.Value == "COMPLETED")
            {
                return;
            }

            if (clock.Elapsed > limit)
            {
                throw Fail($"{Py.Repr(key)} replication status still {Py.Repr(head.ReplicationStatus?.Value)}");
            }

            await ctx.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
