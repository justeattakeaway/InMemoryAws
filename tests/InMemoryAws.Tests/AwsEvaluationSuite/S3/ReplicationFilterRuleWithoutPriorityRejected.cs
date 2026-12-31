// Translated from behavioral/s3/check_replication_filter_rule_without_priority_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.replication-filter-rule-without-priority-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ReplicationFilterRuleWithoutPriorityRejected
{
    private const string Check = "replication-filter-rule-without-priority-rejected";
    private const string NoPriority =
        "Priority must be specified for this version of Cross Region Replication configuration " +
        "schema. Please refer to S3 Developer Guide for more information.";

    /// <summary>
    /// A replication rule that uses Filter is refused without Priority and nothing is applied;
    /// the same rule with Priority is accepted, and a Prefix-only rule needs no Priority.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_PutBucketReplication.html
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/replication-add-config.html
    /// </summary>
    [Test]
    [DisplayName("s3.replication-filter-rule-without-priority-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;

        // The check creates an IAM role S3 can assume only to name it here; the cloud checks no role it doesn't have.
        var roleArn = ctx.RoleArn(FidelityContext.UniqueName("sim2real-behav-replprio-"));
        var destination = await VersionedBucket(ctx, "sim2real-behav-replprio-dst-");
        var source = await VersionedBucket(ctx, "sim2real-behav-replprio-src-");
        var target = $"arn:aws:s3:::{destination}";

        Task Put(ReplicationRule rule) => S3Fidelity.PutReplication(s3, source, roleArn, rule);

        ReplicationRule WithPriority() => new()
        {
            Id = "ledger",
            Status = ReplicationRuleStatus.Enabled,
            Priority = 4,
            Filter = new ReplicationRuleFilter { Prefix = "ledger/" },
            DeleteMarkerReplication = new DeleteMarkerReplication { Status = DeleteMarkerReplicationStatus.Disabled },
            Destination = new ReplicationDestination { BucketArn = target },
        };

        await Accept(ctx, () => Put(WithPriority()));
        var applied = await ReplicationReadBack.Rules(ctx, s3, source);
        Ensure(applied is not null && applied.Count == 1, $"the accepted rule reads back as {ReplicationReadBack.RulesRepr(applied)}");
        Ensure(
            (applied![0].Priority, ReplicationReadBack.FilterRepr(applied[0].Filter)) == (4, "{'Prefix': 'ledger/'}"),
            $"the accepted rule reads back as {ReplicationReadBack.RuleRepr(applied[0])}");

        await s3.DeleteBucketReplicationAsync(new DeleteBucketReplicationRequest { BucketName = source });
        Ensure(await ReplicationReadBack.Rules(ctx, s3, source) is null, "DeleteBucketReplication left a configuration behind");

        var withoutPriority = WithPriority();
        withoutPriority.Priority = null;
        var error = await S3Fidelity.Error(() => Put(withoutPriority), "expected the call to be refused, but it succeeded");
        var got = (error.Code, error.Message);
        Ensure(got == ("InvalidRequest", NoPriority), $"a Filter rule without Priority was answered {S3Fidelity.Repr(got)}");
        var leftOver = await ReplicationReadBack.Rules(ctx, s3, source);
        Ensure(leftOver is null, $"the refused rule left a configuration behind: {ReplicationReadBack.RulesRepr(leftOver)}");

#pragma warning disable CS0618 // The check writes and reads the V1 schema's rule-level Prefix.
        var prefixOnly = new ReplicationRule
        {
            Id = "ledger",
            Status = ReplicationRuleStatus.Enabled,
            Prefix = "ledger/",
            Destination = new ReplicationDestination { BucketArn = target },
        };
        await Put(prefixOnly);
        var legacy = await ReplicationReadBack.Rules(ctx, s3, source);
        Ensure(legacy is not null && legacy.Count == 1, $"the Prefix rule reads back as {ReplicationReadBack.RulesRepr(legacy)}");
        Ensure(
            legacy![0].Prefix == "ledger/" && legacy[0].Filter is null,
            $"the Prefix-only rule reads back as {ReplicationReadBack.RuleRepr(legacy[0])}");
#pragma warning restore CS0618

        await Put(WithPriority());
        var restored = await ReplicationReadBack.Rules(ctx, s3, source);
        Ensure(
            restored is not null && restored.Select(r => r.Priority).SequenceEqual([4]),
            $"the rule restated with Priority reads back as {ReplicationReadBack.RulesRepr(restored)}");
    }

    private static async Task<string> VersionedBucket(FidelityContext ctx, string prefix)
    {
        var s3 = ctx.S3;
        var name = await S3Fidelity.CreateBucket(ctx, prefix);
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = name, TagSet = [new Tag { Key = "sim2real", Value = Check }] });
        await S3Fidelity.PutVersioning(s3, name, "Enabled");
        return name;
    }

    /// <summary>Send <paramref name="put"/> until S3 accepts it, waiting only while a new role is still propagating.</summary>
    private static async Task Accept(FidelityContext ctx, Func<Task> put)
    {
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var error = await FidelityContext.CaptureError(put);
            if (error is null)
            {
                return;
            }

            if (error.Code != "InvalidArgument" || ctx.TimeLeftSeconds < 30 || attempt == 7)
            {
                throw error.Exception;
            }

            await ctx.Delay(TimeSpan.FromSeconds(Math.Min(Math.Pow(2, attempt), 16)));
        }
    }
}
