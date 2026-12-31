// Translated from behavioral/s3/check_replication_carries_a_later_tag_change_to_the_existing_replica.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.replication-carries-a-later-tag-change-to-the-existing-replica</summary>
[Category("AwsEvaluationSuite")]
public sealed class ReplicationCarriesALaterTagChangeToTheExistingReplica
{
    private const string Check = "replication-carries-a-later-tag-change-to-the-existing-replica";

    /// <summary>
    /// GetBucketReplication returns the rule PutBucketReplication set; an object under its prefix
    /// reaches the destination as a REPLICA of the same version with its tags, and a later
    /// PutObjectTagging on the source replaces the replica's tag set in place, adding no version.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/replication-what-is-isnot-replicated.html
    /// </summary>
    [Test]
    [DisplayName("s3.replication-carries-a-later-tag-change-to-the-existing-replica")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        const string partition = "aws";

        // The check creates an IAM role (and its inline policy) only to name it here, waits for it and
        // assumes it once to see it is usable; the cloud checks no role it doesn't have, so the role is a stand-in.
        var role = FidelityContext.UniqueName("sim2real-repl-");
        var roleArn = ctx.RoleArn(role);
        var source = await MakeBucket(ctx, s3, "sim2real-repl-src-");
        var dest = await MakeBucket(ctx, s3, "sim2real-repl-dst-");
        var dstArn = $"arn:{partition}:s3:::{dest}";

        var rule = new ReplicationRule
        {
            Id = "tagged-docs",
            Priority = 1,
            Filter = new ReplicationRuleFilter { Prefix = "docs/" },
            Status = ReplicationRuleStatus.Enabled,
            DeleteMarkerReplication = new DeleteMarkerReplication { Status = DeleteMarkerReplicationStatus.Disabled },
            Destination = new ReplicationDestination { BucketArn = dstArn, StorageClass = S3StorageClass.Standard },
        };
        await S3Fidelity.PutReplication(s3, source, roleArn, rule);
        var conf = (await s3.GetBucketReplicationAsync(new GetBucketReplicationRequest { BucketName = source })).Configuration;
        Ensure(conf.Role == roleArn, "GetBucketReplication returned a role other than the one put");
        Ensure(conf.Rules.Count == 1, $"GetBucketReplication returned {conf.Rules.Count} rules, expected 1");
        var got = conf.Rules[0];
        Ensure(got.Id == rule.Id, $"rule member ID read {Py.Repr(got.Id)}, put {Py.Repr(rule.Id)}");
        Ensure(got.Priority == rule.Priority, $"rule member Priority read {Py.Repr(got.Priority)}, put {Py.Repr(rule.Priority)}");
        Ensure(
            ReplicationReadBack.FilterRepr(got.Filter) == ReplicationReadBack.FilterRepr(rule.Filter),
            $"rule member Filter read {ReplicationReadBack.FilterRepr(got.Filter)}, put {ReplicationReadBack.FilterRepr(rule.Filter)}");
        Ensure(got.Status?.Value == "Enabled", $"rule member Status read {Py.Repr(got.Status?.Value)}, put 'Enabled'");
        Ensure(
            got.DeleteMarkerReplication?.Status?.Value == "Disabled",
            $"rule member DeleteMarkerReplication read {Py.Repr(got.DeleteMarkerReplication?.Status?.Value)}, put {{'Status': 'Disabled'}}");
        Ensure(got.Destination?.BucketArn == dstArn, "the rule's destination bucket did not read back");
        Ensure(got.Destination?.StorageClass?.Value == "STANDARD", $"the rule's destination storage class read {Py.Repr(got.Destination?.StorageClass?.Value)}");

        const string key = "docs/report.txt";
        var put = await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = source,
            Key = key,
            ContentBody = "quarterly figures",
            TagSet = [new Tag { Key = "stage", Value = "draft" }],
        });
        await Until(async () => (await s3.GetObjectMetadataAsync(source, key)).ReplicationStatus?.Value, s => s == "COMPLETED", "source ReplicationStatus COMPLETED");
        var replica = (await Until(() => HeadOrNone(s3, dest, key), h => h is not null, "the replica"))!;
        Ensure(replica.ReplicationStatus?.Value == "REPLICA", $"the destination copy reports ReplicationStatus {Py.Repr(replica.ReplicationStatus?.Value)}");
        Ensure(replica.VersionId == put.VersionId, "the replica does not carry the source version's id");
        var first = await TagSet(s3, dest, key);
        Ensure(Same(first, ("stage", "draft")), $"the replica's tags are {Py.Repr(first)}, expected the upload's");

        (string Key, string Value)[] later = [("stage", "final"), ("owner", "finance")];
        await s3.PutObjectTaggingAsync(new PutObjectTaggingRequest
        {
            BucketName = source,
            Key = key,
            Tagging = new Tagging { TagSet = [.. later.Select(t => new Tag { Key = t.Key, Value = t.Value })] },
        });
        var synced = await Until(() => TagSet(s3, dest, key), t => Same(t, later), "the replica's updated tag set");
        Ensure(Same(synced, later), $"the replica's tags are {Py.Repr(synced)}, expected {Py.Repr(later.ToDictionary(t => t.Key, t => t.Value))}");
        var bytes = await S3Fidelity.GetBytes(s3, dest, key);
        Ensure(bytes.AsSpan().SequenceEqual("quarterly figures"u8), "the replica's bytes differ from the source's");
        Ensure((await s3.GetObjectMetadataAsync(dest, key)).VersionId == put.VersionId, "after the tag change the replica's current version is not the source version");
        var versions = (await s3.ListVersionsAsync(new ListVersionsRequest { BucketName = dest, Prefix = key })).Versions ?? [];
        var keys = versions.Where(v => v.IsDeleteMarker != true).Select(v => v.Key).ToList();
        Ensure(keys.SequenceEqual([key]), $"the destination holds {keys.Count} versions under the key, expected exactly 1");
    }

    private static async Task<string> MakeBucket(FidelityContext ctx, IAmazonS3 s3, string prefix)
    {
        var name = await S3Fidelity.CreateBucket(ctx, prefix);
        await S3Fidelity.TagBucket(s3, name, Check);
        await S3Fidelity.EnableVersioning(s3, name);
        return name;
    }

    /// <summary><c>_until(read, done, what)</c>: polls with a growing pause (1 s, x1.5, at most 2 s) for up to 600 s.</summary>
    private static async Task<T> Until<T>(Func<Task<T>> read, Func<T, bool> done, string what, double budgetS = 600.0)
    {
        var clock = FidelityTime.StartNew();
        var pause = 1.0;
        while (true)
        {
            var value = await read();
            if (done(value))
            {
                return value;
            }

            Ensure(clock.Elapsed.TotalSeconds <= budgetS, $"{what} not reached in {budgetS:F0}s; last read {Py.Repr(value)}");
            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 1.5, 2.0);
        }
    }

    private static async Task<GetObjectMetadataResponse?> HeadOrNone(IAmazonS3 s3, string bucket, string key)
    {
        var (head, error) = await FidelityContext.Capture(() => s3.GetObjectMetadataAsync(bucket, key));
        if (error is null)
        {
            return head;
        }

        return S3Fidelity.HeadError(error).Code == "404" ? null : throw error.Exception;
    }

    private static async Task<Dictionary<string, string>> TagSet(IAmazonS3 s3, string bucket, string key) =>
        ((await s3.GetObjectTaggingAsync(new GetObjectTaggingRequest { BucketName = bucket, Key = key })).Tagging ?? [])
            .ToDictionary(t => t.Key, t => t.Value, StringComparer.Ordinal);

    private static bool Same(Dictionary<string, string> got, params (string Key, string Value)[] want) =>
        got.Count == want.Length && want.All(w => got.TryGetValue(w.Key, out var v) && v == w.Value);
}
