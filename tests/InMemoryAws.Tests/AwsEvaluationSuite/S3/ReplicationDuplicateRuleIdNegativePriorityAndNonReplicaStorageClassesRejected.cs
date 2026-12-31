// Translated from behavioral/s3/check_replication_duplicate_rule_id_negative_priority_and_non_replica_storage_classes_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.replication-duplicate-rule-id-negative-priority-and-non-replica-storage-classes-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ReplicationDuplicateRuleIdNegativePriorityAndNonReplicaStorageClassesRejected
{
    private const string Check = "replication-duplicate-rule-id-negative-priority-and-non-replica-storage-classes-rejected";

    private static readonly (string? Code, string? Message) NotFound = ("ReplicationConfigurationNotFoundError", "The replication configuration was not found");

    private static readonly (string? Code, string? Message) Malformed =
        ("MalformedXML", "The XML you provided was not well-formed or did not validate against our published schema");

    /// <summary>
    /// PutBucketReplication refuses two rules sharing an ID, a Priority of -1 and an OUTPOSTS or
    /// EXPRESS_ONEZONE destination class, storing nothing; distinct IDs, Priority 0 and STANDARD_IA
    /// are accepted and read back.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/replication-add-config.html
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_PutBucketReplication.html
    /// </summary>
    [Test]
    [DisplayName("s3.replication-duplicate-rule-id-negative-priority-and-non-replica-storage-classes-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var source = await ReplicationRefusals.NewVersionedBucket(ctx, s3, "sim2real-rprio-src-", Check);
        var target = await ReplicationRefusals.NewVersionedBucket(ctx, s3, "sim2real-rprio-dst-", Check);

        // The check creates an IAM role S3 can assume, allowed to read the source and write replicas
        // into the target; the cloud checks no role it doesn't have, so the role is a stand-in named here only.
        var role = FidelityContext.UniqueName("sim2real-rprio-");
        var roleArn = ctx.RoleArn(role);
        Ensure(roleArn == $"arn:aws:iam::{ctx.Account}:role/{role}", $"CreateRole returned the ARN {Py.Repr(roleArn)}");

        Task Put(params ReplicationRule[] rules) => S3Fidelity.PutReplication(s3, source, roleArn, rules);

        // The legal neighbours together: distinct IDs, the lowest Priority, a replica storage class.
        ReplicationRule[] legal = [Rule("alpha", 0, "left/", target, "STANDARD_IA"), Rule("beta", 1, "right/", target)];
        await ReplicationRefusals.UntilAccepted(ctx, () => Put(legal));
        ctx.OnCleanup(() => ReplicationRefusals.Teardown(() => s3.DeleteBucketReplicationAsync(new DeleteBucketReplicationRequest { BucketName = source }), "NoSuchBucket"));
        var stored = (await s3.GetBucketReplicationAsync(new GetBucketReplicationRequest { BucketName = source })).Configuration;
        var byId = stored.Rules.ToDictionary(r => r.Id);
        var ids = byId.Keys.Order(StringComparer.Ordinal).ToList();
        Ensure(ids.SequenceEqual(["alpha", "beta"]), $"the stored rule IDs were {Py.Repr(ids)}");
        Ensure(byId["alpha"].Priority == 0, $"rule alpha stored Priority {ReplicationReadBack.RuleRepr(byId["alpha"])}");
        Ensure(
            byId["alpha"].Destination?.StorageClass?.Value == "STANDARD_IA",
            $"rule alpha stored Destination {ReplicationReadBack.DestinationRepr(byId["alpha"].Destination)}");

        await s3.DeleteBucketReplicationAsync(new DeleteBucketReplicationRequest { BucketName = source });
        var gone = await ReplicationRefusals.UntilGone(ctx, source);
        Ensure(gone == NotFound, $"after DeleteBucketReplication the read answered {S3Fidelity.Repr(gone)}");

        var got = await ReplicationRefusals.Refused(() => Put(Rule("twin", 1, "left/", target), Rule("twin", 2, "right/", target)));
        Ensure(got == ("InvalidArgument", "Rule Id must be unique"), $"two rules sharing the ID 'twin' answered {S3Fidelity.Repr(got)}");
        var after = await ReplicationReadBack.GetRefusal(ctx, source);
        Ensure(after == NotFound, $"after the duplicate-ID refusal the read answered {S3Fidelity.Repr(after)}");

        got = await ReplicationRefusals.Refused(() => Put(Rule("below", -1, "left/", target)));
        Ensure(
            got == ("InvalidRequest", "Priority must be between 0 and 2147483647."),
            $"a rule with Priority -1 answered {S3Fidelity.Repr(got)}");
        after = await ReplicationReadBack.GetRefusal(ctx, source);
        Ensure(after == NotFound, $"after the Priority -1 refusal the read answered {S3Fidelity.Repr(after)}");

        foreach (var storage in new[] { "OUTPOSTS", "EXPRESS_ONEZONE" })
        {
            got = await ReplicationRefusals.Refused(() => Put(Rule("cls", 1, "left/", target, storage)));
            Ensure(got == Malformed, $"a destination StorageClass of {storage} answered {S3Fidelity.Repr(got)}");
            after = await ReplicationReadBack.GetRefusal(ctx, source);
            Ensure(after == NotFound, $"after the {storage} refusal the read answered {S3Fidelity.Repr(after)}");
        }
    }

    /// <summary><c>_rule(rule_id, priority, prefix, target, storage)</c>.</summary>
    private static ReplicationRule Rule(string id, int priority, string prefix, string target, string? storage = null)
    {
        var rule = S3Fidelity.Rule(id, priority, prefix, $"arn:aws:s3:::{target}");
        if (storage is not null)
        {
            rule.Destination.StorageClass = storage;
        }

        return rule;
    }
}
