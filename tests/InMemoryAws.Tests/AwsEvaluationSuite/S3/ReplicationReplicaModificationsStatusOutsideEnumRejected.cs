// Translated from behavioral/s3/check_replication_replica_modifications_status_outside_enum_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.replication-replica-modifications-status-outside-enum-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ReplicationReplicaModificationsStatusOutsideEnumRejected
{
    /// <summary>
    /// Replica modification sync in a replication rule is Enabled or Disabled: Paused is refused as
    /// malformed and the stored sync status stays, while switching it to Enabled is accepted.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_SourceSelectionCriteria.html
    /// </summary>
    [Test]
    [DisplayName("s3.replication-replica-modifications-status-outside-enum-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;

        // The check creates an IAM role only to name it here; the cloud checks no role it doesn't have.
        var roleArn = ctx.RoleArn(FidelityContext.UniqueName("sim2real-behav-s3rm-"));

        var src = await VersionedBucket(ctx, s3, "sim2real-behav-s3rm-src-");
        var dest = await VersionedBucket(ctx, s3, "sim2real-behav-s3rm-dst-");

        await S3Fidelity.PutReplication(s3, src, roleArn, SyncRule(dest, "Disabled"));
        ctx.OnCleanup(() => Teardown(() => s3.DeleteBucketReplicationAsync(new DeleteBucketReplicationRequest { BucketName = src }), "NoSuchBucket"));
        var first = await SyncStatus(s3, src);
        Ensure(first == "['Disabled']", $"stored sync status read {first}");

        var refused = await S3Fidelity.Error(
            () => S3Fidelity.PutReplication(s3, src, roleArn, SyncRule(dest, "Paused")),
            "expected the call to be refused, but it succeeded");
        Ensure(
            refused.Code == "MalformedXML",
            $"ReplicaModifications status Paused answered {Py.Repr(refused.Code)} ({Py.Repr(refused.Message)})");
        Ensure(
            refused.Message == "The XML you provided was not well-formed or did not validate against our published schema",
            $"ReplicaModifications status Paused answered the message {Py.Repr(refused.Message)}");
        var held = await SyncStatus(s3, src);
        Ensure(held == "['Disabled']", $"after the refused put the replica sync status was {held}");

        await S3Fidelity.PutReplication(s3, src, roleArn, SyncRule(dest, "Enabled"));
        var now = await SyncStatus(s3, src);
        Ensure(now == "['Enabled']", $"after putting Enabled the replica sync status was {now}");
    }

    private static ReplicationRule SyncRule(string dest, string sync) => new()
    {
        Id = "two-way",
        Priority = 1,
        Status = ReplicationRuleStatus.Enabled,
        Filter = new ReplicationRuleFilter(),
        SourceSelectionCriteria = new SourceSelectionCriteria
        {
            ReplicaModifications = new ReplicaModifications { Status = new ReplicaModificationsStatus(sync) },
        },
        DeleteMarkerReplication = new DeleteMarkerReplication { Status = DeleteMarkerReplicationStatus.Disabled },
        Destination = new ReplicationDestination { BucketArn = $"arn:aws:s3:::{dest}" },
    };

    /// <summary><c>_sync_status(s3, bucket)</c>, as Python's <c>repr</c> of the list shows it.</summary>
    private static async Task<string> SyncStatus(IAmazonS3 s3, string bucket)
    {
        var rules = (await s3.GetBucketReplicationAsync(new GetBucketReplicationRequest { BucketName = bucket })).Configuration.Rules;
        return "[" + string.Join(", ", rules.Select(r => Py.Repr(r.SourceSelectionCriteria?.ReplicaModifications?.Status?.Value))) + "]";
    }

    private static async Task<string> VersionedBucket(FidelityContext ctx, IAmazonS3 s3, string prefix)
    {
        var name = await S3Fidelity.CreateBucket(ctx, prefix);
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
