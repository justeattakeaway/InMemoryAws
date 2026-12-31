// Translated from behavioral/s3/check_put_bucket_replication_with_a_role_name_instead_of_an_arn_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-bucket-replication-with-a-role-name-instead-of-an-arn-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutBucketReplicationWithARoleNameInsteadOfAnArnRejected
{
    private const string Check = "put-bucket-replication-with-a-role-name-instead-of-an-arn-rejected";
    private static readonly (string, string) BadRole = ("InvalidArgument", "Invalid Role specified in replication configuration");
    private static readonly (string, string) NotConfigured = ("ReplicationConfigurationNotFoundError", "The replication configuration was not found");

    /// <summary>
    /// PutBucketReplication refuses a Role given as a bare role name rather than an IAM role ARN,
    /// storing nothing; the same configuration naming the role's ARN is stored and read back.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_ReplicationConfiguration.html
    /// </summary>
    [Test]
    [DisplayName("s3.put-bucket-replication-with-a-role-name-instead-of-an-arn-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;

        // The check creates an IAM role S3 can assume only to name it here (by name, then by ARN); the
        // cloud checks no role it doesn't have.
        var roleName = FidelityContext.UniqueName("sim2real-repl-role");
        var roleArn = ctx.RoleArn(roleName);
        var src = await VersionedBucket(ctx, "sim2real-repl-src");
        var dst = await VersionedBucket(ctx, "sim2real-repl-dst");

        var got = await Refusal(() => s3.PutBucketReplicationAsync(Config(src, roleName, dst)));
        Ensure(got == BadRole, $"a bare role name as Role gave {S3Fidelity.Repr(got)}; expected {S3Fidelity.Repr(BadRole)}");

        // The .NET SDK answers GetBucketReplication's 404 as an empty success; the refusal is read off the wire.
        var absent = await S3Fidelity.RawError(ctx, "GET", $"{src}?replication", "expected the call to be refused, but it succeeded");
        got = (absent.Code, absent.Message);
        Ensure(
            got == NotConfigured,
            $"after the refused put, GetBucketReplication gave {S3Fidelity.Repr(got)}; expected {S3Fidelity.Repr(NotConfigured)}");

        await PutOnceRoleIsVisible(ctx, s3, Config(src, roleArn, dst));
        var stored = (await s3.GetBucketReplicationAsync(new GetBucketReplicationRequest { BucketName = src })).Configuration;
        Ensure(stored.Role == roleArn, $"the stored Role was {Py.Repr(stored.Role)}; expected the role's ARN");
        var dests = stored.Rules.Select(r => r.Destination.BucketArn).ToList();
        Ensure(
            dests.SequenceEqual([$"arn:aws:s3:::{dst}"]),
            $"stored destinations {Py.Repr(dests)}; expected the one bucket");

        got = await Refusal(() => s3.PutBucketReplicationAsync(Config(src, roleName, dst)));
        Ensure(got == BadRole, $"replacing with a bare role name gave {S3Fidelity.Repr(got)}; expected {S3Fidelity.Repr(BadRole)}");
        var kept = (await s3.GetBucketReplicationAsync(new GetBucketReplicationRequest { BucketName = src })).Configuration;
        Ensure(kept.Role == roleArn, $"the refused replacement changed the stored Role to {Py.Repr(kept.Role)}");
    }

    private static async Task<(string?, string?)> Refusal(Func<Task> call)
    {
        var error = await S3Fidelity.Error(call, "expected the call to be refused, but it succeeded");
        return (error.Code, error.Message);
    }

    private static async Task<string> VersionedBucket(FidelityContext ctx, string prefix)
    {
        var s3 = ctx.S3;
        var name = await S3Fidelity.CreateBucket(ctx, prefix);
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = name, TagSet = [new Tag { Key = "sim2real", Value = Check }] });
        await S3Fidelity.PutVersioning(s3, name, "Enabled");
        return name;
    }

    private static PutBucketReplicationRequest Config(string src, string role, string dst) => new()
    {
        BucketName = src,
        Configuration = new ReplicationConfiguration
        {
            Role = role,
            Rules =
            [
                new ReplicationRule
                {
                    Id = "all-objects",
                    Priority = 1,
                    Status = ReplicationRuleStatus.Enabled,
                    Filter = new ReplicationRuleFilter { Prefix = "" },
                    DeleteMarkerReplication = new DeleteMarkerReplication { Status = DeleteMarkerReplicationStatus.Disabled },
                    Destination = new ReplicationDestination { BucketArn = $"arn:aws:s3:::{dst}" },
                },
            ],
        },
    };

    /// <summary>PutBucketReplication with a freshly created role, retried while IAM propagates it.</summary>
    private static async Task PutOnceRoleIsVisible(FidelityContext ctx, IAmazonS3 s3, PutBucketReplicationRequest request)
    {
        var clock = FidelityTime.StartNew();
        var limit = TimeSpan.FromSeconds(Math.Max(20.0, Math.Min(90.0, ctx.TimeLeftSeconds - 60.0)));
        var delay = 2.0;
        for (var i = 0; i < 10; i++)
        {
            var error = await FidelityContext.CaptureError(() => s3.PutBucketReplicationAsync(request));
            if (error is null)
            {
                return;
            }

            if (error.Code != "InvalidRequest" || clock.Elapsed > limit)
            {
                throw error.Exception;
            }

            await ctx.Delay(TimeSpan.FromSeconds(delay));
            delay = Math.Min(delay * 2, 16.0);
        }

        throw Fail("PutBucketReplication never accepted the new role within 10 attempts");
    }
}
