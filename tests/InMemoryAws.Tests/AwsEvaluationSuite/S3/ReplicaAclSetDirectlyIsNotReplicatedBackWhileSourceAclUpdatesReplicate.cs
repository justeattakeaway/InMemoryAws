// Translated from behavioral/s3/check_replica_acl_set_directly_is_not_replicated_back_while_source_acl_updates_replicate.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.replica-acl-set-directly-is-not-replicated-back-while-source-acl-updates-replicate</summary>
[Category("AwsEvaluationSuite")]
public sealed class ReplicaAclSetDirectlyIsNotReplicatedBackWhileSourceAclUpdatesReplicate
{
    private const string Check = "replica-acl-set-directly-is-not-replicated-back-while-source-acl-updates-replicate";
    private const string Key = "ledger/entry.txt";
    private static readonly byte[] Body = "replicated entry\n"u8.ToArray();

    /// <summary>
    /// Same-account replication copies a source ACL update onto the replica, while an ACL the replica owner
    /// sets on the replica itself takes effect there and never reaches the source.
    /// </summary>
    [Test]
    [DisplayName("s3.replica-acl-set-directly-is-not-replicated-back-while-source-acl-updates-replicate")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;

        // _role(ctx, iam, source, dest): IAM is not emulated; the role exists only so its ARN can go on the
        // replication configuration, which S3 stores and never assumes.
        var roleArn = ctx.RoleArn(FidelityContext.UniqueName("sim2real-repl-"));
        var dest = await S3Fidelity.AclBucket(ctx, "sim2real-radst-", Check, ObjectOwnership.ObjectWriter, versioned: true);
        var source = await S3Fidelity.AclBucket(ctx, "sim2real-rasrc-", Check, ObjectOwnership.ObjectWriter, versioned: true);
        ctx.OnCleanup(async () =>
        {
            try
            {
                await s3.DeleteBucketReplicationAsync(new DeleteBucketReplicationRequest { BucketName = source });
            }
            catch (AmazonS3Exception ex) when (ex.ErrorCode == "NoSuchBucket")
            {
            }
        });
        await S3Fidelity.PutReplication(s3, source, roleArn, new ReplicationRule
        {
            Id = "all",
            Priority = 1,
            Status = ReplicationRuleStatus.Enabled,
            Filter = new ReplicationRuleFilter(),
            DeleteMarkerReplication = new DeleteMarkerReplication { Status = DeleteMarkerReplicationStatus.Disabled },
            Destination = new ReplicationDestination { BucketArn = $"arn:aws:s3:::{dest}" },
        });

        // _await_role(ctx, role_arn, source) assumes the role (STS) only to wait out IAM propagation before
        // the first write; with no such role there is nothing to wait for.
        var version = (await s3.PutObjectAsync(new PutObjectRequest { BucketName = source, Key = Key, InputStream = new MemoryStream(Body) })).VersionId;
        var status = await Until(
            ctx,
            async () => (await Head(s3, source, version)).ReplicationStatus?.Value,
            s => s is "COMPLETED" or "FAILED",
            "the source version reaching a terminal replication status",
            600.0);
        Ensure(status == "COMPLETED", $"the source version's replication ended {Py.Repr(status)}");
        var replica = await Head(s3, dest, version);
        Ensure(
            replica.ReplicationStatus?.Value == "REPLICA",
            $"the destination copy reports replication status {Py.Repr(replica.ReplicationStatus?.Value)}");
        using (var response = await s3.GetObjectAsync(new GetObjectRequest { BucketName = dest, Key = Key, VersionId = version }))
        {
            Ensure((await S3Fidelity.ReadBody(response)).SequenceEqual(Body), "the replica's bytes differ from the source's");
        }

        var owner = (await S3Fidelity.ObjectAcl(s3, source, Key, version)).Owner.Id;
        Ensure(
            (await Grants(s3, dest, version)).SequenceEqual([(owner, "FULL_CONTROL")]),
            $"the replica should carry the source ACL; it has {Py.Repr(await Grants(s3, dest, version))}");

        // A source ACL update replicates: measure how long it takes to reach the replica.
        var started = FidelityTime.StartNew();
        await SetGrants(s3, source, version, owner, "FULL_CONTROL", "READ_ACP");
        List<(string?, string?)> fromSource = [.. new (string?, string?)[] { (owner, "FULL_CONTROL"), (owner, "READ_ACP") }.Order()];
        await Until(
            ctx,
            () => Grants(s3, dest, version),
            g => g.SequenceEqual(fromSource),
            "the source ACL update reaching the replica",
            600.0);
        var latency = started.Elapsed.TotalSeconds;

        // The replica owner changes the replica's ACL directly.
        await SetGrants(s3, dest, version, owner, "FULL_CONTROL", "WRITE_ACP");
        List<(string?, string?)> onReplica = [.. new (string?, string?)[] { (owner, "FULL_CONTROL"), (owner, "WRITE_ACP") }.Order()];
        Ensure(
            (await Grants(s3, dest, version)).SequenceEqual(onReplica),
            $"the replica's own ACL change did not take: {Py.Repr(await Grants(s3, dest, version))}");
        Ensure(
            (await Head(s3, dest, version)).ReplicationStatus?.Value == "REPLICA",
            "a direct ACL change must leave the replica a replica");

        // It must not flow back: hold the source ACL over three times the forward latency.
        var window = Math.Min(Math.Max(10.0, 3 * latency), Budget(ctx, 300.0));
        var clock = FidelityTime.StartNew();
        var seen = new List<List<(string?, string?)>>();
        while (clock.Elapsed.TotalSeconds < window)
        {
            var grants = await Grants(s3, source, version);
            if (!grants.SequenceEqual(fromSource))
            {
                seen.Add(grants);
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        Ensure(seen.Count == 0, $"the source ACL changed after the replica's own update: {Py.Repr(seen)}");
        var versions = (await S3Fidelity.Versions(s3, source, Key)).Select(v => v.VersionId).ToList();
        Ensure(versions.SequenceEqual([version]), $"the source holds versions {versions.Count} where one was written");
    }

    /// <summary><c>_budget(ctx, cap)</c>.</summary>
    private static double Budget(FidelityContext ctx, double cap) => Math.Max(30.0, Math.Min(cap, ctx.TimeLeftSeconds - 90.0));

    private static Task<GetObjectMetadataResponse> Head(IAmazonS3 s3, string bucket, string version) =>
        s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = Key, VersionId = version });

    /// <summary><c>_grants(s3, bucket, version)</c>: sorted (grantee id or URI, permission) pairs.</summary>
    private static async Task<List<(string?, string?)>> Grants(IAmazonS3 s3, string bucket, string version) =>
        [.. (await S3Fidelity.ObjectAcl(s3, bucket, Key, version)).Grants.Select(g => (g.Grantee?.CanonicalUser ?? g.Grantee?.URI ?? string.Empty, g.Permission?.Value)).Order()];

    /// <summary><c>_set_grants(s3, bucket, version, owner, permissions)</c>.</summary>
    private static Task SetGrants(IAmazonS3 s3, string bucket, string version, string owner, params string[] permissions) =>
        s3.PutObjectAclAsync(new PutObjectAclRequest
        {
            BucketName = bucket,
            Key = Key,
            VersionId = version,
            AccessControlPolicy = new S3AccessControlList
            {
                Owner = new Owner { Id = owner },
                Grants = [.. permissions.Select(p => S3Fidelity.UserGrant(owner, new S3Permission(p)))],
            },
        });

    /// <summary><c>_until(ctx, probe, done, what, cap)</c>: polls every 2 seconds until <paramref name="done"/> holds.</summary>
    private static async Task<T> Until<T>(FidelityContext ctx, Func<Task<T>> probe, Func<T, bool> done, string what, double cap)
    {
        var deadline = Budget(ctx, cap);
        var clock = FidelityTime.StartNew();
        var last = await probe();
        while (!done(last))
        {
            if (clock.Elapsed.TotalSeconds > deadline)
            {
                throw Fail($"{what} never held; last read {Py.Repr(last)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
            last = await probe();
        }

        return last;
    }
}
