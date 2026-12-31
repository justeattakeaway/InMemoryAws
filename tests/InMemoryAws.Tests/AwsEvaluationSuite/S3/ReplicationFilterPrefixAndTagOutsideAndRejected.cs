// Translated from behavioral/s3/check_replication_filter_prefix_and_tag_outside_and_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.replication-filter-prefix-and-tag-outside-and-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ReplicationFilterPrefixAndTagOutsideAndRejected
{
    private static readonly Tag BucketTag = new() { Key = "sim2real", Value = "replication-filter-union" };

    /// <summary>
    /// A replication Filter names exactly one Prefix, Tag or And: a Prefix beside a Tag without an
    /// And wrapper is refused and stores nothing, while the same pair wrapped in And is stored.
    /// </summary>
    [Test]
    [DisplayName("s3.replication-filter-prefix-and-tag-outside-and-rejected")]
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

        // botocore sends the bare Filter exactly as the check builds it; the document goes over raw HTTP
        // so the .NET SDK's marshaller can't reshape it.
        var bare = ReplicationReadBack.ConfigurationXml(
            roleArn,
            "<Rule><ID>tenant-logs</ID><Priority>1</Priority>" +
            "<Filter><Prefix>logs/</Prefix><Tag><Key>tier</Key><Value>gold</Value></Tag></Filter>" +
            "<Status>Enabled</Status>" +
            $"<Destination><Bucket>arn:aws:s3:::{ReplicationReadBack.Escape(destination)}</Bucket></Destination>" +
            "<DeleteMarkerReplication><Status>Disabled</Status></DeleteMarkerReplication></Rule>");
        var expected = ("MalformedXML", "The XML you provided was not well-formed or did not validate against our published schema");
        var got = await Refusal(ctx, source, bare);
        Ensure(got == expected, $"Prefix and Tag outside And: expected {S3Fidelity.Repr(expected)}, got {S3Fidelity.Repr(got)}");

        var absent = await ReplicationReadBack.GetRefusal(ctx, source);
        Ensure(
            absent == ("ReplicationConfigurationNotFoundError", "The replication configuration was not found"),
            $"after the refused put, GetBucketReplication answered {S3Fidelity.Repr(absent)}");

        // The legal neighbour: the same prefix and tag wrapped in And are stored.
        await PutUntilRoleVisible(ctx, s3, source, roleArn, rule);
        var rules = (await s3.GetBucketReplicationAsync(new GetBucketReplicationRequest { BucketName = source })).Configuration.Rules;
        Ensure(rules.Count == 1, $"expected one stored rule, got {ReplicationReadBack.RulesRepr(rules)}");
        var storedFilter = rules[0].Filter;
        var keys = new List<string>();
        if (storedFilter?.Prefix is not null)
        {
            keys.Add("Prefix");
        }

        if (storedFilter?.Tag is not null)
        {
            keys.Add("Tag");
        }

        if (storedFilter?.And is not null)
        {
            keys.Add("And");
        }

        Ensure(keys.SequenceEqual(["And"]), $"stored filter keys {Py.Repr(keys.Order(StringComparer.Ordinal).ToList())}");
        Ensure(
            ReplicationReadBack.AndRepr(storedFilter!.And!) == "{'Prefix': 'logs/', 'Tags': [{'Key': 'tier', 'Value': 'gold'}]}",
            $"stored And filter {ReplicationReadBack.AndRepr(storedFilter.And!)}");

        // Refused again over a stored rule, the unwrapped pair leaves that rule as it was.
        var again = await Refusal(ctx, source, bare);
        Ensure(again == expected, $"Prefix and Tag outside And on a configured bucket: {S3Fidelity.Repr(again)}");
        var after = (await s3.GetBucketReplicationAsync(new GetBucketReplicationRequest { BucketName = source })).Configuration.Rules;
        Ensure(
            ReplicationReadBack.RulesRepr(after) == ReplicationReadBack.RulesRepr(rules),
            $"the refused put changed the stored rules to {ReplicationReadBack.RulesRepr(after)}");
    }

    private static async Task<(string? Code, string? Message)> Refusal(FidelityContext ctx, string bucket, string xml)
    {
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
