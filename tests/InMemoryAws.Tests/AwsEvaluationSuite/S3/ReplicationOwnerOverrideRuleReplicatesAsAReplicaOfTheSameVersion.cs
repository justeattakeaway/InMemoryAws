// Translated from behavioral/s3/check_replication_owner_override_rule_replicates_as_a_replica_of_the_same_version.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.replication-owner-override-rule-replicates-as-a-replica-of-the-same-version</summary>
[Category("AwsEvaluationSuite")]
public sealed class ReplicationOwnerOverrideRuleReplicatesAsAReplicaOfTheSameVersion
{
    private const string Check = "replication-owner-override-rule-replicates-as-a-replica-of-the-same-version";
    private const string Prefix = "ledgers/";
    private const string Key = Prefix + "2024-q4.csv";
    private const string Body = "account,amount\nalpha,120\nbeta,75\n";
    private const double ReplicationDeadlineSeconds = 600.0;

    /// <summary>
    /// A rule overriding replica ownership to the bucket owner's own account is stored as written
    /// and replicates: the copy lands in the destination as a REPLICA of the same version and bytes.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/replication-change-owner.html
    /// </summary>
    [Test]
    [DisplayName("s3.replication-owner-override-rule-replicates-as-a-replica-of-the-same-version")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;

        // sts:GetCallerIdentity only gives the partition: the caller is the account's root user.
        var partition = ctx.CallerArn.Split(':')[1];

        var source = await MakeBucket(ctx, s3, "sim2real-behav-aco-src-");
        var target = await MakeBucket(ctx, s3, "sim2real-behav-aco-dst-");
        var roleArn = await S3Fidelity.ReplicationRole(ctx, FidelityContext.UniqueName("sim2real-behav-s3-aco-"), source, [target], writes: ["s3:ReplicateObject", "s3:ReplicateDelete", "s3:ReplicateTags", "s3:ObjectOwnerOverrideToBucketOwner"]);
        var dstArn = $"arn:{partition}:s3:::{target}";

        await S3Fidelity.PutReplication(s3, source, roleArn, new ReplicationRule
        {
            Id = "ledgers-to-owner",
            Priority = 1,
            Status = ReplicationRuleStatus.Enabled,
            Filter = new ReplicationRuleFilter { Prefix = Prefix },
            DeleteMarkerReplication = new DeleteMarkerReplication { Status = DeleteMarkerReplicationStatus.Disabled },
            Destination = new ReplicationDestination
            {
                BucketArn = dstArn,
                AccountId = ctx.Account,
                AccessControlTranslation = new AccessControlTranslation { Owner = OwnerOverride.Destination },
            },
        });
        var stored = (await s3.GetBucketReplicationAsync(new GetBucketReplicationRequest { BucketName = source })).Configuration;
        Ensure(stored.Role == roleArn, $"stored role differs from the one put: {Py.Repr(stored.Role)}");
        var rules = stored.Rules;
        Ensure(rules.Count == 1, $"expected the one rule that was put, read back {rules.Count} rules");
        var dest = rules[0].Destination;
        Ensure(
            dest.AccountId == ctx.Account,
            $"Destination.Account must read back as the bucket owner's account; got {Py.Repr(dest.AccountId)}");
        Ensure(
            dest.AccessControlTranslation?.Owner?.Value == "Destination",
            "AccessControlTranslation must read back as Owner=Destination; got " +
            Py.Repr(dest.AccessControlTranslation?.Owner?.Value));
        Ensure(dest.BucketArn == dstArn, $"Destination.Bucket read back as {Py.Repr(dest.BucketArn)}");

        // fixed-wait: the role is assumed by S3 in the background, and no API reports IAM propagation.
        await ctx.Delay(TimeSpan.FromSeconds(10));
        var version = (await s3.PutObjectAsync(new PutObjectRequest { BucketName = source, Key = Key, ContentBody = Body })).VersionId;

        var settled = await WaitFor(
            ctx,
            async () => (await Head(s3, source, Key))?.ReplicationStatus?.Value,
            status => status is "COMPLETED" or "FAILED",
            "the source object's replication reaching a terminal status");
        Ensure(settled == "COMPLETED", $"the source object's ReplicationStatus settled at {Py.Repr(settled)}");

        var replica = (await WaitFor(
            ctx,
            () => Head(s3, target, Key),
            h => h is not null,
            "the replica appearing in the destination bucket"))!;
        Ensure(
            replica.ReplicationStatus?.Value == "REPLICA",
            "the destination copy must report ReplicationStatus REPLICA; got " +
            Py.Repr(replica.ReplicationStatus?.Value));
        Ensure(
            replica.VersionId == version,
            "a replica keeps the source version id; source version and replica version differ " +
            $"({version.Length} and {replica.VersionId?.Length} characters)");
        using var response = await s3.GetObjectAsync(new GetObjectRequest { BucketName = target, Key = Key, VersionId = version });
        var body = Encoding.UTF8.GetString(await S3Fidelity.ReadBody(response));
        Ensure(body == Body, $"replica bytes differ from what was written: {Py.Repr(body)}");
    }

    private static async Task<string> MakeBucket(FidelityContext ctx, IAmazonS3 s3, string prefix)
    {
        var name = await S3Fidelity.CreateBucket(ctx, prefix);
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = name, TagSet = [new Tag { Key = "sim2real", Value = Check }] });
        await S3Fidelity.PutVersioning(s3, name, "Enabled");
        return name;
    }

    /// <summary>Re-read until <paramref name="done"/> holds; the wait stops inside the check's own budget.</summary>
    private static async Task<T> WaitFor<T>(FidelityContext ctx, Func<Task<T>> read, Func<T, bool> done, string what, double floorSeconds = 30.0)
    {
        var budget = Math.Min(ReplicationDeadlineSeconds, Math.Max(floorSeconds, ctx.TimeLeftSeconds - 60.0));
        var clock = FidelityTime.StartNew();
        var pause = 1.0;
        while (true)
        {
            var value = await read();
            if (done(value))
            {
                return value;
            }

            if (clock.Elapsed.TotalSeconds > budget)
            {
                throw Fail($"{what} did not happen within {budget:F0}s; last read {Py.Repr(value?.ToString())}");
            }

            await ctx.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 2, 8.0);
        }
    }

    /// <summary>HeadObject, or null for a 404.</summary>
    private static async Task<GetObjectMetadataResponse?> Head(IAmazonS3 s3, string bucket, string key)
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
}
