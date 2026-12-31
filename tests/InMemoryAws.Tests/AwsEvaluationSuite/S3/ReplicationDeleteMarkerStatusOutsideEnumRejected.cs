// Translated from behavioral/s3/check_replication_delete_marker_status_outside_enum_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.replication-delete-marker-status-outside-enum-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ReplicationDeleteMarkerStatusOutsideEnumRejected
{
    /// <summary>
    /// A replication rule's DeleteMarkerReplication status is Enabled or Disabled: Paused is refused as
    /// malformed and the rule already stored keeps its status, while Enabled replaces it.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_DeleteMarkerReplication.html
    /// </summary>
    [Test]
    [DisplayName("s3.replication-delete-marker-status-outside-enum-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;

        // The check creates an IAM role S3 can assume only to name it here; the cloud checks no role it doesn't have.
        var roleArn = ctx.RoleArn(FidelityContext.UniqueName("sim2real-behav-s3dm-"));

        var src = await VersionedBucket(ctx, "sim2real-behav-s3dm-src-");
        var dest = await VersionedBucket(ctx, "sim2real-behav-s3dm-dst-");

        await s3.PutBucketReplicationAsync(PrefixRule(src, roleArn, dest, "Disabled"));
        var initial = await MarkerStatus(s3, src);
        Ensure(initial.SequenceEqual(["Disabled"]), $"stored status read {Py.Repr(initial)}");

        var error = await S3Fidelity.Error(
            () => s3.PutBucketReplicationAsync(PrefixRule(src, roleArn, dest, "Paused")),
            "expected the call to be refused, but it succeeded");
        var (code, msg) = (error.Code, error.Message);
        Ensure(code == "MalformedXML", $"DeleteMarkerReplication status Paused answered {Py.Repr(code)} ({Py.Repr(msg)})");
        Ensure(
            msg == "The XML you provided was not well-formed or did not validate against our published schema",
            $"DeleteMarkerReplication status Paused answered the message {Py.Repr(msg)}");
        var held = await MarkerStatus(s3, src);
        Ensure(held.SequenceEqual(["Disabled"]), $"after the refused put the delete marker status was {Py.Repr(held)}");

        await s3.PutBucketReplicationAsync(PrefixRule(src, roleArn, dest, "Enabled"));
        var now = await MarkerStatus(s3, src);
        Ensure(now.SequenceEqual(["Enabled"]), $"after putting Enabled the delete marker status was {Py.Repr(now)}");
    }

    private static async Task<string> VersionedBucket(FidelityContext ctx, string prefix)
    {
        var name = await S3Fidelity.CreateBucket(ctx, prefix);
        await S3Fidelity.PutVersioning(ctx.S3, name, "Enabled");
        return name;
    }

    private static PutBucketReplicationRequest PrefixRule(string src, string roleArn, string dest, string markerStatus) => new()
    {
        BucketName = src,
        Configuration = new ReplicationConfiguration
        {
            Role = roleArn,
            Rules =
            [
                new ReplicationRule
                {
                    Id = "archive",
                    Priority = 1,
                    Status = ReplicationRuleStatus.Enabled,
                    Filter = new ReplicationRuleFilter { Prefix = "archive/" },
                    DeleteMarkerReplication = new DeleteMarkerReplication { Status = DeleteMarkerReplicationStatus.FindValue(markerStatus) },
                    Destination = new ReplicationDestination { BucketArn = $"arn:aws:s3:::{dest}" },
                },
            ],
        },
    };

    private static async Task<List<string?>> MarkerStatus(IAmazonS3 s3, string bucket)
    {
        var rules = (await s3.GetBucketReplicationAsync(new GetBucketReplicationRequest { BucketName = bucket })).Configuration.Rules;
        return [.. rules.Select(r => (string?)r.DeleteMarkerReplication?.Status?.Value)];
    }
}
