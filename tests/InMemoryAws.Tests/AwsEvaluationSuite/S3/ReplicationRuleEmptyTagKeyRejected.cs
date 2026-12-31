// Translated from behavioral/s3/check_replication_rule_empty_tag_key_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.replication-rule-empty-tag-key-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ReplicationRuleEmptyTagKeyRejected
{
    /// <summary>
    /// A replication rule filtered on a one-character tag key is stored, while an empty tag key
    /// is refused and leaves the stored rule as it was.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_PutBucketReplication.html
    /// </summary>
    [Test]
    [DisplayName("s3.replication-rule-empty-tag-key-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        // The SDK enforces the key's minimum length itself in boto3; the .NET SDK sends it as is.
        var s3 = ctx.S3;

        // The check creates an IAM role S3 can assume only to name it here; the cloud checks no role it doesn't have.
        var roleArn = ctx.RoleArn(FidelityContext.UniqueName("sim2real-behav-s3rk-"));

        var src = await VersionedBucket(ctx, "sim2real-behav-s3rk-src-");
        var dest = await VersionedBucket(ctx, "sim2real-behav-s3rk-dst-");

        await S3Fidelity.PutReplication(s3, src, roleArn, TagRule(dest, "t"));
        var stored = await StoredRules(s3, src);
        Ensure(
            stored.Select(r => FilterRepr(r.Filter)).SequenceEqual(["{'Tag': {'Key': 't', 'Value': 'hot'}}"]),
            $"a one-character tag key read back as [{string.Join(", ", stored.Select(r => FilterRepr(r.Filter)))}]");

        var error = await S3Fidelity.Error(
            () => S3Fidelity.PutReplication(s3, src, roleArn, TagRule(dest, "")),
            "expected the call to be refused, but it succeeded");
        var (code, msg) = (error.Code, error.Message ?? "");
        Ensure(code == "InvalidRequest", $"an empty tag key answered {Py.Repr(code)} ({Py.Repr(msg)})");
        Ensure(msg == "Tag key cannot be empty.", $"an empty tag key answered the message {Py.Repr(msg)}");

        var after = await StoredRules(s3, src);
        Ensure(
            after.Select(r => (r.Id, FilterRepr(r.Filter))).SequenceEqual([("by-tag", "{'Tag': {'Key': 't', 'Value': 'hot'}}")]),
            $"after the refused put the stored rules were [{string.Join(", ", after.Select(r => $"({Py.Repr(r.Id)}, {FilterRepr(r.Filter)})"))}]");
    }

    private static ReplicationRule TagRule(string dest, string key) => new()
    {
        Id = "by-tag",
        Priority = 1,
        Status = ReplicationRuleStatus.Enabled,
        Filter = new ReplicationRuleFilter { Tag = new Tag { Key = key, Value = "hot" } },
        DeleteMarkerReplication = new DeleteMarkerReplication { Status = DeleteMarkerReplicationStatus.Disabled },
        Destination = new ReplicationDestination { BucketArn = $"arn:aws:s3:::{dest}" },
    };

    private static async Task<List<ReplicationRule>> StoredRules(IAmazonS3 s3, string bucket) =>
        (await s3.GetBucketReplicationAsync(new GetBucketReplicationRequest { BucketName = bucket })).Configuration.Rules;

    /// <summary>A rule's <c>Filter</c> as boto3 reads it back, as a Python dict repr.</summary>
    private static string FilterRepr(ReplicationRuleFilter? filter)
    {
        if (filter is null)
        {
            return "None";
        }

        var parts = new List<string>();
        if (filter.Prefix is not null)
        {
            parts.Add($"'Prefix': {Py.Repr(filter.Prefix)}");
        }

        if (filter.Tag is { } tag)
        {
            parts.Add($"'Tag': {{'Key': {Py.Repr(tag.Key)}, 'Value': {Py.Repr(tag.Value)}}}");
        }

        if (filter.And is not null)
        {
            parts.Add("'And': {...}");
        }

        return "{" + string.Join(", ", parts) + "}";
    }

    /// <summary><c>_versioned_bucket(ctx, s3, prefix)</c>.</summary>
    private static async Task<string> VersionedBucket(FidelityContext ctx, string prefix)
    {
        var name = await S3Fidelity.CreateBucket(ctx, prefix);
        await ctx.S3.PutBucketVersioningAsync(new PutBucketVersioningRequest
        {
            BucketName = name,
            VersioningConfig = new S3BucketVersioningConfig { Status = VersionStatus.Enabled },
        });
        return name;
    }
}
