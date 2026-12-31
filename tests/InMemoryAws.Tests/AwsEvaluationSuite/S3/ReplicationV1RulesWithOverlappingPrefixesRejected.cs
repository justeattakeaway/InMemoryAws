// Translated from behavioral/s3/check_replication_v1_rules_with_overlapping_prefixes_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.replication-v1-rules-with-overlapping-prefixes-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ReplicationV1RulesWithOverlappingPrefixesRejected
{
    private const string Check = "replication-v1-rules-with-overlapping-prefixes-rejected";

    /// <summary>
    /// Two V1 replication rules whose rule-level prefixes overlap are refused and store nothing;
    /// disjoint V1 prefixes are accepted, and the same overlap is accepted as prioritised V2 Filters.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/replication-add-config.html
    /// </summary>
    [Test]
    [DisplayName("s3.replication-v1-rules-with-overlapping-prefixes-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var source = await VersionedBucket(ctx, s3, "sim2real-ovlsrc-");
        var dest = await VersionedBucket(ctx, s3, "sim2real-ovldst-");
        // The check creates an IAM role (and its inline policy) only to name it here; the cloud checks no role it doesn't have.
        var roleArn = ctx.RoleArn(FidelityContext.UniqueName("sim2real-ovlrep-"));
        var target = $"arn:aws:s3:::{dest}";
        ctx.OnCleanup(() => IgnoreMissing(() => s3.DeleteBucketReplicationAsync(new DeleteBucketReplicationRequest { BucketName = source }), "NoSuchBucket"));

#pragma warning disable CS0618 // The check writes the V1 schema's rule-level Prefix.
        ReplicationRule V1(string rid, string prefix) => new()
        {
            Id = rid,
            Prefix = prefix,
            Status = ReplicationRuleStatus.Enabled,
            Destination = new ReplicationDestination { BucketArn = target },
        };

        var got = await S3Fidelity.Error(
            () => S3Fidelity.PutReplication(s3, source, roleArn, V1("outer", "logs/"), V1("inner", "logs/app/")),
            "the call was expected to be refused but it succeeded");
        Ensure(
            (got.Code, got.Message) == ("InvalidRequest", "Found overlapping prefixes 'logs/' and 'logs/app/'"),
            $"overlapping V1 prefixes were refused with {S3Fidelity.Repr((got.Code, got.Message))}");
        await NoReplication(ctx, source);

        await S3Fidelity.PutReplication(s3, source, roleArn, V1("outer", "logs/"), V1("other", "data/"));
        var rules = await Rules(s3, source);
        var v1Read = rules.Select(r => (r.Id, r.Prefix)).Order().ToList();
        Ensure(
            v1Read.SequenceEqual([("other", "data/"), ("outer", "logs/")]),
            $"disjoint V1 rules read back as [{string.Join(", ", v1Read.Select(r => $"({Py.Repr(r.Id)}, {Py.Repr(r.Prefix)})"))}]");
#pragma warning restore CS0618

        ReplicationRule V2(string rid, string prefix, int priority) => new()
        {
            Id = rid,
            Filter = new ReplicationRuleFilter { Prefix = prefix },
            Priority = priority,
            DeleteMarkerReplication = new DeleteMarkerReplication { Status = DeleteMarkerReplicationStatus.Disabled },
            Status = ReplicationRuleStatus.Enabled,
            Destination = new ReplicationDestination { BucketArn = target },
        };

        await S3Fidelity.PutReplication(s3, source, roleArn, V2("outer", "logs/", 1), V2("inner", "logs/app/", 2));
        rules = await Rules(s3, source);
        var v2Read = rules.Select(r => (r.Id, r.Filter?.Prefix, r.Priority)).Order().ToList();
        Ensure(
            v2Read.SequenceEqual([("inner", "logs/app/", 2), ("outer", "logs/", 1)]),
            $"overlapping V2 rules read back as [{string.Join(", ", v2Read.Select(r => $"({Py.Repr(r.Id)}, {Py.Repr(r.Item2)}, {r.Priority})"))}]");
    }

    private static async Task<List<ReplicationRule>> Rules(IAmazonS3 s3, string bucket) =>
        (await s3.GetBucketReplicationAsync(new GetBucketReplicationRequest { BucketName = bucket })).Configuration.Rules;

    private static async Task NoReplication(FidelityContext ctx, string bucket)
    {
        // The .NET SDK answers GetBucketReplication's 404 as an empty success; the refusal is read off the wire.
        var got = await S3Fidelity.RawError(ctx, "GET", $"{bucket}?replication", "the call was expected to be refused but it succeeded");
        Ensure(
            (got.Code, got.Message) == ("ReplicationConfigurationNotFoundError", "The replication configuration was not found"),
            $"a refused put left a replication configuration behind: {S3Fidelity.Repr((got.Code, got.Message))}");
    }

    private static async Task<string> VersionedBucket(FidelityContext ctx, IAmazonS3 s3, string prefix)
    {
        var name = await S3Fidelity.CreateBucket(ctx, prefix);
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = name, TagSet = [new Tag { Key = "sim2real", Value = Check }] });
        await S3Fidelity.PutVersioning(s3, name, "Enabled");
        return name;
    }

    /// <summary>Run <paramref name="undo"/>; only the listed not-found codes count as already gone.</summary>
    private static async Task IgnoreMissing(Func<Task> undo, params string[] codes)
    {
        try
        {
            await undo();
        }
        catch (AmazonS3Exception ex) when (codes.Contains(ex.ErrorCode))
        {
        }
    }
}
