// Translated from behavioral/s3/check_s3_replication_rules_read_back_member_for_member_by_rule_id.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-replication-rules-read-back-member-for-member-by-rule-id</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3ReplicationRulesReadBackMemberForMemberByRuleId
{
    private const string Check = "s3-replication-rules-read-back-member-for-member-by-rule-id";

    /// <summary>
    /// GetBucketReplication returns the role and, rule by rule, every filter, priority, status,
    /// delete-marker, replica-modification and destination member PutBucketReplication set.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-replication-rules-read-back-member-for-member-by-rule-id")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;

        // The check creates an IAM role (and its inline policy) first only to name it here; the cloud
        // checks no role it doesn't have.
        var roleArn = ctx.RoleArn(FidelityContext.UniqueName("sim2real-repl-role-"));
        var partition = roleArn.Split(':')[1];

        var source = await VersionedBucket(ctx, s3, "sim2real-repl-src-");
        var target = await VersionedBucket(ctx, s3, "sim2real-repl-dst-");
        var targetArn = $"arn:{partition}:s3:::{target}";

        var taggedRule = new ReplicationRule
        {
            Id = "ledger-to-infrequent",
            Priority = 2,
            Status = ReplicationRuleStatus.Enabled,
            Filter = new ReplicationRuleFilter
            {
                And = new ReplicationRuleAndOperator { Prefix = "ledger/", Tags = [new Tag { Key = "team", Value = "ledger" }] },
            },
            DeleteMarkerReplication = new DeleteMarkerReplication { Status = DeleteMarkerReplicationStatus.Disabled },
            SourceSelectionCriteria = new SourceSelectionCriteria
            {
                ReplicaModifications = new ReplicaModifications { Status = ReplicaModificationsStatus.Enabled },
            },
            Destination = new ReplicationDestination { BucketArn = targetArn, StorageClass = S3StorageClass.StandardInfrequentAccess },
        };
        var prefixRule = new ReplicationRule
        {
            Id = "audit-paused",
            Priority = 1,
            Status = ReplicationRuleStatus.Disabled,
            Filter = new ReplicationRuleFilter { Prefix = "audit/" },
            DeleteMarkerReplication = new DeleteMarkerReplication { Status = DeleteMarkerReplicationStatus.Enabled },
            Destination = new ReplicationDestination { BucketArn = targetArn, StorageClass = S3StorageClass.GlacierInstantRetrieval },
        };

        // A role created moments ago may not be usable by S3 yet; retry only that refusal, bounded.
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var error = await FidelityContext.CaptureError(() => S3Fidelity.PutReplication(s3, source, roleArn, taggedRule, prefixRule));
            if (error is null)
            {
                break;
            }

            if (error.Code != "InvalidRequest" || attempt == 7 || ctx.TimeLeftSeconds < 30)
            {
                throw error.Exception;
            }

            await ctx.Delay(TimeSpan.FromSeconds(Math.Min(Math.Pow(2, attempt), 8)));
        }

        var got = (await s3.GetBucketReplicationAsync(new GetBucketReplicationRequest { BucketName = source })).Configuration;
        Ensure(got.Role == roleArn, "Role is not the ARN of the role the put named");
        var byId = got.Rules.ToDictionary(r => r.Id, StringComparer.Ordinal);
        var ids = byId.Keys.Order(StringComparer.Ordinal).ToList();
        Ensure(
            ids.SequenceEqual(["audit-paused", "ledger-to-infrequent"]),
            $"rule ids read back as [{string.Join(", ", ids.Select(Py.Repr))}]");

        var tagged = byId["ledger-to-infrequent"];
        Ensure(tagged.Priority == 2, $"Priority read back as {Py.Repr(tagged.Priority)}");
        Ensure(tagged.Status?.Value == "Enabled", $"Status read back as {Py.Repr(tagged.Status?.Value)}");
        var conj = tagged.Filter?.And;
        Ensure(conj?.Prefix == "ledger/", $"Filter.And.Prefix read back as {AndRepr(conj)}");
        Ensure(
            conj?.Tags is [{ Key: "team", Value: "ledger" }],
            $"Filter.And.Tags read back as {AndRepr(conj)}");
        Ensure(
            tagged.DeleteMarkerReplication?.Status?.Value == "Disabled",
            $"DeleteMarkerReplication read back as {StatusRepr(tagged.DeleteMarkerReplication?.Status?.Value)}");
        Ensure(
            tagged.SourceSelectionCriteria?.ReplicaModifications?.Status?.Value == "Enabled",
            $"SourceSelectionCriteria read back as {Py.Repr(tagged.SourceSelectionCriteria?.ReplicaModifications?.Status?.Value)}");
        Ensure(tagged.Destination.BucketArn == targetArn, "Destination.Bucket is not the target bucket's ARN");
        Ensure(
            tagged.Destination.StorageClass?.Value == "STANDARD_IA",
            $"Destination.StorageClass read back as {Py.Repr(tagged.Destination.StorageClass?.Value)}");

        var paused = byId["audit-paused"];
        Ensure(paused.Priority == 1, $"Priority read back as {Py.Repr(paused.Priority)}");
        Ensure(paused.Status?.Value == "Disabled", $"Status read back as {Py.Repr(paused.Status?.Value)}");
        Ensure(
            paused.Filter is { Prefix: "audit/", Tag: null, And: null },
            $"Filter read back as {Py.Repr(paused.Filter?.Prefix)}");
        Ensure(
            paused.DeleteMarkerReplication?.Status?.Value == "Enabled",
            $"DeleteMarkerReplication read back as {StatusRepr(paused.DeleteMarkerReplication?.Status?.Value)}");
        Ensure(paused.Destination.BucketArn == targetArn, "Destination.Bucket is not the target bucket's ARN");
        Ensure(
            paused.Destination.StorageClass?.Value == "GLACIER_IR",
            $"Destination.StorageClass read back as {Py.Repr(paused.Destination.StorageClass?.Value)}");
    }

    private static string AndRepr(ReplicationRuleAndOperator? conj) =>
        conj is null
            ? "None"
            : $"{{'Prefix': {Py.Repr(conj.Prefix)}, 'Tags': [{string.Join(", ", (conj.Tags ?? []).Select(t => $"{{'Key': {Py.Repr(t.Key)}, 'Value': {Py.Repr(t.Value)}}}"))}]}}";

    private static string StatusRepr(string? status) => status is null ? "None" : $"{{'Status': {Py.Repr(status)}}}";

    private static async Task<string> VersionedBucket(FidelityContext ctx, IAmazonS3 s3, string prefix)
    {
        var name = await S3Fidelity.CreateBucket(ctx, prefix);
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = name, TagSet = [new Tag { Key = "sim2real", Value = Check }] });
        await S3Fidelity.PutVersioning(s3, name, "Enabled");
        return name;
    }
}
