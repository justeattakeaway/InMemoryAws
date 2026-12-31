// Translated from behavioral/s3/check_replication_filter_with_two_prefixes_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.replication-filter-with-two-prefixes-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ReplicationFilterWithTwoPrefixesRejected
{
    private static readonly Tag BucketTag = new() { Key = "sim2real", Value = "replication-filter-prefix" };

    /// <summary>
    /// A replication rule filter holds one key prefix: an And filter with two Prefix elements is
    /// refused and stores nothing, while the same rule with one prefix and a tag is stored.
    /// </summary>
    [Test]
    [DisplayName("s3.replication-filter-with-two-prefixes-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var source = await VersionedBucket(ctx, "sim2real-repl-src");
        var destination = await VersionedBucket(ctx, "sim2real-repl-dst");

        // The check creates an IAM role S3 can assume only to name it here; the cloud checks no role it doesn't have.
        var roleArn = ctx.RoleArn(FidelityContext.UniqueName("sim2real-repl-role"));
        var rule = new ReplicationRule
        {
            Id = "tenant-logs",
            Priority = 1,
            Status = ReplicationRuleStatus.Enabled,
            Filter = new ReplicationRuleFilter
            {
                And = new ReplicationRuleAndOperator { Prefix = "logs/", Tags = [new Tag { Key = "tier", Value = "gold" }] },
            },
            DeleteMarkerReplication = new DeleteMarkerReplication { Status = DeleteMarkerReplicationStatus.Disabled },
            Destination = new ReplicationDestination { BucketArn = $"arn:aws:s3:::{destination}" },
        };

        var got = await PutWithSecondPrefix(ctx, source, roleArn, destination);
        var expected = ("InvalidRequest", "An And operator may only contain one 'Prefix'.");
        Ensure(got == expected, $"two-prefix And filter: expected {S3Fidelity.Repr(expected)}, got {S3Fidelity.Repr(got)}");

        var absent = await ReplicationReadBack.GetRefusal(ctx, source);
        Ensure(
            absent.Code == "ReplicationConfigurationNotFoundError",
            $"after the refused put, GetBucketReplication answered {S3Fidelity.Repr(absent)}");
        Ensure(
            absent.Message == "The replication configuration was not found",
            $"after the refused put, GetBucketReplication answered {S3Fidelity.Repr(absent)}");

        // The legal neighbour: the identical rule with its single prefix is stored.
        await PutUntilRoleVisible(ctx, s3, source, roleArn, rule);
        var stored = (await s3.GetBucketReplicationAsync(new GetBucketReplicationRequest { BucketName = source })).Configuration;
        var rules = stored.Rules;
        Ensure(rules.Select(r => r.Id).SequenceEqual(["tenant-logs"]), $"stored rule ids {ReplicationReadBack.RulesRepr(rules)}");
        var andFilter = rules[0].Filter?.And;
        var andRepr = andFilter is null ? "None" : ReplicationReadBack.AndRepr(andFilter);
        Ensure(andFilter?.Prefix == "logs/", $"stored And filter {andRepr}");
        Ensure(
            ReplicationReadBack.TagsRepr(andFilter?.Tags) == "[{'Key': 'tier', 'Value': 'gold'}]",
            $"stored And filter {andRepr}");
        Ensure(stored.Role == roleArn, "the stored rule names a different role than was put");

        // A second two-prefix put on a configured bucket is refused and leaves the rule as it was.
        var again = await PutWithSecondPrefix(ctx, source, roleArn, destination);
        Ensure(again == expected, $"two-prefix And filter on a configured bucket: {S3Fidelity.Repr(again)}");
        var after = (await s3.GetBucketReplicationAsync(new GetBucketReplicationRequest { BucketName = source })).Configuration.Rules;
        Ensure(
            ReplicationReadBack.RulesRepr(after) == ReplicationReadBack.RulesRepr(rules),
            $"the refused put changed the stored rules to {ReplicationReadBack.RulesRepr(after)}");
    }

    /// <summary>
    /// PutBucketReplication whose And filter carries a second Prefix element, which no SDK shape can
    /// express: the check extends botocore's serialized body before it is sent, so the same document is
    /// sent here over raw HTTP.
    /// </summary>
    private static async Task<(string? Code, string? Message)> PutWithSecondPrefix(FidelityContext ctx, string bucket, string roleArn, string destination)
    {
        var xml = ReplicationReadBack.ConfigurationXml(
            roleArn,
            "<Rule><ID>tenant-logs</ID><Priority>1</Priority>" +
            "<Filter><And><Prefix>logs/</Prefix><Prefix>audit/</Prefix><Tag><Key>tier</Key><Value>gold</Value></Tag></And></Filter>" +
            "<Status>Enabled</Status>" +
            $"<Destination><Bucket>arn:aws:s3:::{ReplicationReadBack.Escape(destination)}</Bucket></Destination>" +
            "<DeleteMarkerReplication><Status>Disabled</Status></DeleteMarkerReplication></Rule>");
        var got = await ReplicationReadBack.RawPut(ctx, bucket, xml);
        return got == (null, null) ? throw Fail("expected a refusal, but the call succeeded") : got;
    }

    /// <summary>A tagged, versioned bucket whose every version is deleted with it.</summary>
    private static async Task<string> VersionedBucket(FidelityContext ctx, string stem)
    {
        var s3 = ctx.S3;
        var name = await S3Fidelity.CreateBucket(ctx, stem);
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = name, TagSet = [BucketTag] });
        await S3Fidelity.PutVersioning(s3, name, "Enabled");
        return name;
    }

    /// <summary>PutBucketReplication, retried while a just-created role has not yet propagated.</summary>
    private static async Task PutUntilRoleVisible(FidelityContext ctx, IAmazonS3 s3, string bucket, string role, ReplicationRule rule)
    {
        var limit = Math.Max(20.0, Math.Min(90.0, ctx.TimeLeftSeconds - 60));
        var clock = FidelityTime.StartNew();
        for (var attempt = 0; attempt < 10; attempt++)
        {
            var error = await FidelityContext.CaptureError(() => S3Fidelity.PutReplication(s3, bucket, role, rule));
            if (error is null)
            {
                return;
            }

            if (error.Code != "InvalidRequest" || clock.Elapsed.TotalSeconds > limit)
            {
                throw error.Exception;
            }

            await ctx.Delay(TimeSpan.FromSeconds(Math.Min(Math.Pow(2, attempt), 10)));
        }

        throw Fail("PutBucketReplication still refused after 10 attempts");
    }
}
