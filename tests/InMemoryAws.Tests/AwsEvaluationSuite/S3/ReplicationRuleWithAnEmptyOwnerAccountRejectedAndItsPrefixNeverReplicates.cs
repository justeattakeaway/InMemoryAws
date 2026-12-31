// Translated from behavioral/s3/check_replication_rule_with_an_empty_owner_account_rejected_and_its_prefix_never_replicates.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Net;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.replication-rule-with-an-empty-owner-account-rejected-and-its-prefix-never-replicates</summary>
[Category("AwsEvaluationSuite")]
public sealed class ReplicationRuleWithAnEmptyOwnerAccountRejectedAndItsPrefixNeverReplicates
{
    private const string Check = "replication-rule-with-an-empty-owner-account-rejected-and-its-prefix-never-replicates";
    private const string Standing = "invoices/";
    private const string Added = "archive/";
    private const double PollDeadlineSeconds = 600.0;

    /// <summary>
    /// Adding an ownership-override rule whose Account is empty is refused InvalidArgument; nothing
    /// is stored, so its prefix stays ineligible while the standing rule keeps replicating.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/replication-change-owner.html
    /// </summary>
    [Test]
    [DisplayName("s3.replication-rule-with-an-empty-owner-account-rejected-and-its-prefix-never-replicates")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        // sts:GetCallerIdentity only gives the partition here.
        const string part = "aws";
        var src = await VersionedBucket(ctx, "sim2real-behav-eoa-src-");
        var dst = await VersionedBucket(ctx, "sim2real-behav-eoa-dst-");
        var roleArn = await S3Fidelity.ReplicationRole(ctx, FidelityContext.UniqueName("sim2real-behav-s3-eoa-"), src, [dst], writes: ["s3:ReplicateObject", "s3:ReplicateDelete", "s3:ReplicateTags", "s3:ObjectOwnerOverrideToBucketOwner"]);
        var dstArn = $"arn:{part}:s3:::{dst}";

        var standing = Rule("invoices", 1, Standing, new ReplicationDestination { BucketArn = dstArn });
        await S3Fidelity.PutReplication(s3, src, roleArn, standing);

        ReplicationRule AddedRule(string account) => Rule("archive-to-owner", 2, Added, new ReplicationDestination
        {
            BucketArn = dstArn,
            AccountId = account,
            AccessControlTranslation = new AccessControlTranslation { Owner = OwnerOverride.Destination },
        });

        var error = await S3Fidelity.Error(
            () => S3Fidelity.PutReplication(s3, src, roleArn, standing, AddedRule("")),
            "expected S3 to refuse the call, but it succeeded");
        var got = (error.Code, error.Message);
        Ensure(
            got == ("InvalidArgument", "Account must contain a valid AccountId"),
            "an override rule with an empty Account must be refused InvalidArgument " +
            $"'Account must contain a valid AccountId'; got {S3Fidelity.Repr(got)}");
        var kept = await RuleIds(s3, src);
        Ensure(
            kept.SequenceEqual(["invoices"]),
            $"the refused put must leave only the standing rule; read [{string.Join(", ", kept.Select(Py.Repr))}]");

        // fixed-wait: the role is assumed by S3 in the background, and no API reports IAM propagation.
        await ctx.Delay(TimeSpan.FromSeconds(10));
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = src, Key = Standing + "one.txt", ContentBody = "standing rule object\n" });
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = src, Key = Added + "one.txt", ContentBody = "refused rule object\n" });
        var ineligible = await Status(s3, src, Added + "one.txt");
        Ensure(
            ineligible == "<none>",
            "an object under the refused rule's prefix matches no stored rule and carries no " +
            $"ReplicationStatus; read {Py.Repr(ineligible)}");
        var done = await Until(
            ctx,
            () => Status(s3, src, Standing + "one.txt"),
            v => v is "COMPLETED" or "FAILED",
            "the standing rule's object to finish replicating");
        Ensure(done == "COMPLETED", $"the standing rule's object settled at {Py.Repr(done)}");
        await Until(
            ctx,
            () => Status(s3, dst, Standing + "one.txt"),
            v => v == "REPLICA",
            "the standing rule's replica in the destination");
        var stray = await Status(s3, dst, Added + "one.txt");
        Ensure(stray is null, $"nothing under the refused prefix may reach the destination; read {Py.Repr(stray)}");

        await S3Fidelity.PutReplication(s3, src, roleArn, standing, AddedRule(ctx.Account));
        var ids = (await RuleIds(s3, src)).Order(StringComparer.Ordinal).ToList();
        Ensure(
            ids.SequenceEqual(["archive-to-owner", "invoices"]),
            $"the corrected put must store both rules; read [{string.Join(", ", ids.Select(Py.Repr))}]");
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = src, Key = Added + "two.txt", ContentBody = "corrected rule object\n" });
        var fixedStatus = await Until(
            ctx,
            () => Status(s3, src, Added + "two.txt"),
            v => v is "COMPLETED" or "FAILED",
            "an object under the corrected rule to finish replicating");
        Ensure(fixedStatus == "COMPLETED", $"an object under the corrected rule settled at {Py.Repr(fixedStatus)}");
    }

    private static ReplicationRule Rule(string ruleId, int priority, string prefix, ReplicationDestination destination) => new()
    {
        Id = ruleId,
        Priority = priority,
        Status = ReplicationRuleStatus.Enabled,
        Filter = new ReplicationRuleFilter { Prefix = prefix },
        DeleteMarkerReplication = new DeleteMarkerReplication { Status = DeleteMarkerReplicationStatus.Disabled },
        Destination = destination,
    };

    private static async Task<List<string>> RuleIds(IAmazonS3 s3, string bucket) =>
        [.. (await s3.GetBucketReplicationAsync(new GetBucketReplicationRequest { BucketName = bucket })).Configuration.Rules.Select(r => r.Id)];

    /// <summary><c>_status(s3, bucket, key)</c>: the ReplicationStatus, <c>"&lt;none&gt;"</c> when it carries none, null when absent.</summary>
    private static async Task<string?> Status(IAmazonS3 s3, string bucket, string key)
    {
        try
        {
            var head = await s3.GetObjectMetadataAsync(bucket, key);
            return head.ReplicationStatus?.Value ?? "<none>";
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    /// <summary><c>_until(read, stop, ctx=..., what=...)</c>: polls with a doubling gap, bounded by the check's time.</summary>
    private static async Task<string?> Until(FidelityContext ctx, Func<Task<string?>> read, Func<string?, bool> stop, string what)
    {
        var cap = Math.Min(PollDeadlineSeconds, Math.Max(30.0, ctx.TimeLeftSeconds - 60.0));
        var clock = FidelityTime.StartNew();
        var gap = 1.0;
        while (true)
        {
            var value = await read();
            if (stop(value))
            {
                return value;
            }

            if (clock.Elapsed.TotalSeconds > cap)
            {
                throw Fail($"waited {cap:F0}s for {what}; last value {Py.Repr(value)}");
            }

            await ctx.Delay(TimeSpan.FromSeconds(gap));
            gap = Math.Min(gap * 2, 8.0);
        }
    }

    /// <summary><c>_versioned_bucket(ctx, s3, prefix)</c>: tagged with the check, versioning enabled.</summary>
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
