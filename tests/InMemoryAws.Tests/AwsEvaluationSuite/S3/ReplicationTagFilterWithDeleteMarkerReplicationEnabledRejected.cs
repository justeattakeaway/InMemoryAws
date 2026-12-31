// Translated from behavioral/s3/check_replication_tag_filter_with_delete_marker_replication_enabled_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.replication-tag-filter-with-delete-marker-replication-enabled-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ReplicationTagFilterWithDeleteMarkerReplicationEnabledRejected
{
    private const string Check = "replication-tag-filter-with-delete-marker-replication-enabled-rejected";

    private const string TagMarkers =
        "Delete marker replication is not supported if any Tag filter is specified. " +
        "Please refer to S3 Developer Guide for more information.";

    /// <summary>
    /// A rule filtering on a tag is refused when it replicates delete markers, alone or inside
    /// And, and nothing is applied; the same rules with delete marker replication off are accepted.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_ReplicationRule.html
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/delete-marker-replication.html
    /// </summary>
    [Test]
    [DisplayName("s3.replication-tag-filter-with-delete-marker-replication-enabled-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        // The check creates an IAM role S3 can assume only to name it here; the cloud checks no role it doesn't have.
        var roleArn = ctx.RoleArn(FidelityContext.UniqueName("sim2real-behav-repltagdm-"));
        var destination = await VersionedBucket(ctx, "sim2real-behav-repltagdm-dst-");
        var source = await VersionedBucket(ctx, "sim2real-behav-repltagdm-src-");
        var targetArn = $"arn:aws:s3:::{destination}";

        Func<Task> Put(ReplicationRule rule) => () => S3Fidelity.PutReplication(s3, source, roleArn, rule);
        Tag Tier() => new() { Key = "tier", Value = "gold" };
        ReplicationRule ByTag(ReplicationRuleFilter filter, string markers) => new()
        {
            Id = "gold",
            Status = ReplicationRuleStatus.Enabled,
            Priority = 2,
            Filter = filter,
            DeleteMarkerReplication = new DeleteMarkerReplication { Status = new DeleteMarkerReplicationStatus(markers) },
            Destination = new ReplicationDestination { BucketArn = targetArn },
        };
        ReplicationRuleFilter TagFilter() => new() { Tag = Tier() };
        ReplicationRuleFilter Nested() => new() { And = new ReplicationRuleAndOperator { Prefix = "ledger/", Tags = [Tier()] } };
        const string tierRepr = "{'Tag': {'Key': 'tier', 'Value': 'gold'}}";
        const string nestedRepr = "{'And': {'Prefix': 'ledger/', 'Tags': [{'Key': 'tier', 'Value': 'gold'}]}}";

        await Accept(ctx, Put(ByTag(TagFilter(), "Disabled")));
        var applied = await Rules(ctx, s3, source);
        Ensure(
            applied is not null && applied.Select(r => FilterRepr(r.Filter)).SequenceEqual([tierRepr]),
            $"the tag rule with marker replication off reads back as {Describe(applied)}");
        await s3.DeleteBucketReplicationAsync(new DeleteBucketReplicationRequest { BucketName = source });
        Ensure(await Rules(ctx, s3, source) is null, "DeleteBucketReplication left a configuration behind");

        var got = await Refusal(Put(ByTag(TagFilter(), "Enabled")));
        Ensure(got == ("InvalidRequest", TagMarkers), $"a tag rule replicating delete markers was answered {S3Fidelity.Repr(got)}");
        var left = await Rules(ctx, s3, source);
        Ensure(left is null, $"the refused tag rule left a configuration behind: {Describe(left)}");

        var gotNested = await Refusal(Put(ByTag(Nested(), "Enabled")));
        Ensure(
            gotNested == ("InvalidRequest", TagMarkers),
            $"a tag inside And with delete marker replication on was answered {S3Fidelity.Repr(gotNested)}");
        left = await Rules(ctx, s3, source);
        Ensure(left is null, $"the refused And rule left a configuration behind: {Describe(left)}");

        await Put(ByTag(new ReplicationRuleFilter { Prefix = "ledger/" }, "Enabled"))();
        var kept = await Rules(ctx, s3, source);
        Ensure(
            kept is not null && kept.Select(r => r.DeleteMarkerReplication?.Status?.Value).SequenceEqual(["Enabled"]),
            $"a prefix rule replicating delete markers reads back as {Describe(kept)}");

        await Put(ByTag(Nested(), "Disabled"))();
        var restored = await Rules(ctx, s3, source);
        Ensure(
            restored is not null && restored.Select(r => FilterRepr(r.Filter)).SequenceEqual([nestedRepr]),
            $"the And rule with marker replication off reads back as {Describe(restored)}");
    }

    /// <summary><c>_error(fn)</c>: (code, message) of the refusal; an unexpected success raises.</summary>
    private static async Task<(string? Code, string? Message)> Refusal(Func<Task> call)
    {
        var error = await S3Fidelity.Error(call, "expected the call to be refused, but it succeeded");
        return (error.Code, error.Message ?? "");
    }

    /// <summary><c>_accept(ctx, put)</c>: sends <paramref name="put"/> until accepted, waiting only while a new role propagates.</summary>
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

    /// <summary>
    /// <c>_rules(s3, bucket)</c>: the bucket's replication rules, or null when it has none. The .NET SDK
    /// answers GetBucketReplication's 404 as an empty success, so whether one exists is read off the wire.
    /// </summary>
    private static async Task<List<ReplicationRule>?> Rules(FidelityContext ctx, IAmazonS3 s3, string bucket)
    {
        var (status, code, message) = await S3Fidelity.Raw(ctx, "GET", $"{bucket}?replication");
        if (code == "ReplicationConfigurationNotFoundError")
        {
            return null;
        }

        Ensure(status < 300, $"GetBucketReplication failed with {S3Fidelity.Repr((code, message))}");
        return (await s3.GetBucketReplicationAsync(new GetBucketReplicationRequest { BucketName = bucket })).Configuration.Rules;
    }

    /// <summary>A rule's <c>Filter</c> as boto3 reads it back, as a Python dict repr.</summary>
    private static string FilterRepr(ReplicationRuleFilter? filter)
    {
        if (filter is null)
        {
            return "None";
        }

        static string TagRepr(Tag t) => $"{{'Key': {Py.Repr(t.Key)}, 'Value': {Py.Repr(t.Value)}}}";
        var parts = new List<string>();
        if (filter.Prefix is not null)
        {
            parts.Add($"'Prefix': {Py.Repr(filter.Prefix)}");
        }

        if (filter.Tag is { } tag)
        {
            parts.Add($"'Tag': {TagRepr(tag)}");
        }

        if (filter.And is { } op)
        {
            var inner = new List<string>();
            if (op.Prefix is not null)
            {
                inner.Add($"'Prefix': {Py.Repr(op.Prefix)}");
            }

            if (op.Tags is { } tags)
            {
                inner.Add($"'Tags': [{string.Join(", ", tags.Select(TagRepr))}]");
            }

            parts.Add($"'And': {{{string.Join(", ", inner)}}}");
        }

        return "{" + string.Join(", ", parts) + "}";
    }

    private static string Describe(List<ReplicationRule>? rules) =>
        rules is null
            ? "None"
            : "[" + string.Join(", ", rules.Select(r =>
                $"{{'ID': {Py.Repr(r.Id)}, 'Filter': {FilterRepr(r.Filter)}, " +
                $"'DeleteMarkerReplication': {{'Status': {Py.Repr(r.DeleteMarkerReplication?.Status?.Value)}}}}}")) + "]";

    /// <summary>The check's bucket setup: created, tagged with the check, versioning enabled, drained at cleanup.</summary>
    private static async Task<string> VersionedBucket(FidelityContext ctx, string prefix)
    {
        var name = await S3Fidelity.CreateBucket(ctx, prefix);
        await ctx.S3.PutBucketTaggingAsync(new PutBucketTaggingRequest
        {
            BucketName = name,
            TagSet = [new Tag { Key = "sim2real", Value = Check }],
        });
        await ctx.S3.PutBucketVersioningAsync(new PutBucketVersioningRequest
        {
            BucketName = name,
            VersioningConfig = new S3BucketVersioningConfig { Status = VersionStatus.Enabled },
        });
        return name;
    }
}
