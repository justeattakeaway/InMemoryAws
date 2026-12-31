// Translated from behavioral/s3/check_put_bucket_replication_empty_destination_account_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-bucket-replication-empty-destination-account-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutBucketReplicationEmptyDestinationAccountRejected
{
    private const string Check = "put-bucket-replication-empty-destination-account-rejected";

    /// <summary>
    /// A replication destination whose Account element is empty is refused with InvalidArgument
    /// and stores nothing, so a new object is not replicated; the same rule naming the bucket
    /// owner's account is accepted, and a later object reaches the destination as a replica.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_PutBucketReplication.html
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/replication-status.html
    /// </summary>
    [Test]
    [DisplayName("s3.put-bucket-replication-empty-destination-account-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;

        // The check creates an IAM role S3 can assume only to name it here; the cloud checks no role it doesn't have.
        var roleArn = ctx.RoleArn(FidelityContext.UniqueName("sim2real-repl-"));
        var source = await VersionedBucket(ctx, "sim2real-replsrc-");
        var target = await VersionedBucket(ctx, "sim2real-repldst-");

        var refused = await S3Fidelity.Error(
            () => FirstUse(ctx, () => s3.PutBucketReplicationAsync(Config(source, roleArn, target, ""))),
            "expected a refusal, got a success");
        var got = (refused.Code, refused.Message);
        Ensure(
            got == ("InvalidArgument", "Account must contain a valid AccountId"),
            $"an empty destination Account gave {S3Fidelity.Repr(got)}");

        // The .NET SDK answers GetBucketReplication's 404 as an empty success; the refusal is read off the wire.
        var absentError = await S3Fidelity.RawError(ctx, "GET", $"{source}?replication", "expected a refusal, got a success");
        var absent = (absentError.Code, absentError.Message);
        Ensure(
            absent == ("ReplicationConfigurationNotFoundError", "The replication configuration was not found"),
            $"after the refusal GetBucketReplication gave {S3Fidelity.Repr(absent)}");

        const string before = "before/unreplicated.txt";
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = source, Key = before, ContentBody = "written while no rule is stored" });
        var head = await s3.GetObjectMetadataAsync(source, before);
        Ensure(
            head.ReplicationStatus is null,
            $"an object written after the refusal reads status {Py.Repr(head.ReplicationStatus?.Value)}");

        await FirstUse(ctx, () => s3.PutBucketReplicationAsync(Config(source, roleArn, target, ctx.Account)));
        var stored = (await s3.GetBucketReplicationAsync(new GetBucketReplicationRequest { BucketName = source })).Configuration;
        var rules = stored.Rules;
        Ensure(rules.Count == 1, $"stored configuration holds {rules.Count} rules");
        var dest = rules[0].Destination;
        Ensure(
            (dest.BucketArn, dest.AccountId) == ($"arn:aws:s3:::{target}", ctx.Account),
            $"stored destination bucket matches: {Py.Repr(dest.BucketArn == $"arn:aws:s3:::{target}")}, " +
            $"account matches the owner: {Py.Repr(dest.AccountId == ctx.Account)}");
        Ensure(stored.Role == roleArn, "the stored Role is not the role the rule named");

        // The check assumes the new role with STS until it is usable before writing; the cloud models no
        // IAM, so the role is usable at once.
        const string key = "after/replicated.txt";
        const string body = "replicated to the destination bucket";
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = source, Key = key, ContentBody = body });
        await ReplicaStatus(ctx, s3, target, key, "REPLICA");
        await ReplicaStatus(ctx, s3, source, key, "COMPLETED");
        var copy = await S3Fidelity.GetBytes(s3, target, key);
        Ensure(
            Encoding.UTF8.GetString(copy) == body,
            $"the replica holds {copy.Length} bytes, the source object {Encoding.UTF8.GetByteCount(body)}");
        var missing = await S3Fidelity.HeadError(s3, target, before, "expected a refusal, got a success");
        Ensure(
            missing.Code == "404",
            $"the object written before the rule reads {S3Fidelity.Repr(missing)} in the destination");
    }

    private static PutBucketReplicationRequest Config(string source, string roleArn, string target, string account) => new()
    {
        BucketName = source,
        Configuration = new ReplicationConfiguration
        {
            Role = roleArn,
            Rules =
            [
                new ReplicationRule
                {
                    Id = "mirror-all",
                    Priority = 1,
                    Status = ReplicationRuleStatus.Enabled,
                    Filter = new ReplicationRuleFilter { Prefix = "" },
                    DeleteMarkerReplication = new DeleteMarkerReplication { Status = DeleteMarkerReplicationStatus.Disabled },
                    Destination = new ReplicationDestination { BucketArn = $"arn:aws:s3:::{target}", AccountId = account },
                },
            ],
        },
    };

    private static async Task<string> VersionedBucket(FidelityContext ctx, string prefix)
    {
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, prefix);
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = bucket, TagSet = [new Tag { Key = "sim2real", Value = Check }] });
        await S3Fidelity.PutVersioning(s3, bucket, "Enabled");
        return bucket;
    }

    /// <summary>True for a refusal naming the replication role, which a just-created role can draw.</summary>
    private static bool RoleNotReady(AwsError error) =>
        error.Code == "InvalidArgument" && (error.Message ?? "").Contains("role", StringComparison.OrdinalIgnoreCase);

    /// <summary>Call <paramref name="call"/>, retrying a bounded number of times only while the new role is propagating.</summary>
    private static async Task FirstUse(FidelityContext ctx, Func<Task> call)
    {
        var pause = 1.0;
        for (var i = 0; i < 8; i++)
        {
            var error = await FidelityContext.CaptureError(call);
            if (error is null)
            {
                return;
            }

            if (!RoleNotReady(error) || ctx.TimeLeftSeconds < pause + 30.0)
            {
                throw error.Exception;
            }

            await ctx.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 2, 16.0);
        }

        await call();
    }

    /// <summary>Poll HeadObject on <paramref name="key"/> until its replication status is <paramref name="wanted"/>; raise on timeout.</summary>
    private static async Task ReplicaStatus(FidelityContext ctx, IAmazonS3 s3, string bucket, string key, string wanted)
    {
        var clock = FidelityTime.StartNew();
        var limit = TimeSpan.FromSeconds(Math.Max(20.0, Math.Min(300.0, ctx.TimeLeftSeconds - 30.0)));
        string? seen = null;
        var pause = 1.0;
        while (clock.Elapsed < limit)
        {
            var (head, error) = await FidelityContext.Capture(() => s3.GetObjectMetadataAsync(bucket, key));
            if (error is not null)
            {
                if (S3Fidelity.HeadError(error).Code is not ("404" or "NoSuchKey"))
                {
                    throw error.Exception;
                }

                seen = "absent";
            }
            else
            {
                seen = head!.ReplicationStatus?.Value;
            }

            if (seen == wanted)
            {
                return;
            }

            await ctx.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 2, 8.0);
        }

        throw Fail(
            $"{Py.Repr(key)} in the {(wanted == "COMPLETED" ? "source" : "destination")} " +
            $"bucket reads replication status {Py.Repr(seen)}, never {Py.Repr(wanted)}");
    }
}
