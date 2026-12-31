// Translated from behavioral/s3/check_replication_destination_with_empty_account_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.replication-destination-with-empty-account-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ReplicationDestinationWithEmptyAccountRejected
{
    private const string Check = "replication-destination-with-empty-account-rejected";
    private const string EmptyAccountMessage = "Account must contain a valid AccountId";
    private static readonly string[] RoleNotReady = ["AccessDenied", "MalformedPolicy"];

    /// <summary>
    /// A replication destination whose Account element is empty is refused with InvalidArgument,
    /// while the same rule naming the bucket owner's account is stored, and stays stored.
    /// </summary>
    [Test]
    [DisplayName("s3.replication-destination-with-empty-account-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;

        // The check creates an IAM role S3 can assume only to name it here; the cloud checks no role it doesn't have.
        var roleArn = ctx.RoleArn(FidelityContext.UniqueName("sim2real-crr-role-"));
        var source = await VersionedBucket(ctx, "sim2real-crr-src-");
        var target = await VersionedBucket(ctx, "sim2real-crr-dst-");

        await PutWhileRoleSettles(ctx, () => s3.PutBucketReplicationAsync(Rules(source, roleArn, target, ctx.Account)));
        var stored = await StoredDestination(ctx, s3, source, ctx.Account);
        Ensure(
            stored.BucketArn == $"arn:aws:s3:::{target}",
            $"stored destination bucket is {Py.Repr(stored.BucketArn)}, expected the target bucket's ARN");

        var error = await S3Fidelity.Error(
            () => s3.PutBucketReplicationAsync(Rules(source, roleArn, target, "")),
            "S3 accepted a configuration it should refuse");
        var got = (error.Code, error.Message);
        Ensure(
            got == ("InvalidArgument", EmptyAccountMessage),
            "an empty destination Account should be refused as " +
            $"('InvalidArgument', {Py.Repr(EmptyAccountMessage)}); got {S3Fidelity.Repr(got)}");

        var after = await StoredDestination(ctx, s3, source, ctx.Account);
        Ensure(ReplicationReadBack.DestinationRepr(after) == ReplicationReadBack.DestinationRepr(stored), $"the refused write changed the stored destination to {ReplicationReadBack.DestinationRepr(after)}");
    }

    private static async Task<string> VersionedBucket(FidelityContext ctx, string prefix)
    {
        var name = await S3Fidelity.CreateBucket(ctx, prefix, tags: [new Tag { Key = "sim2real", Value = Check }]);
        await S3Fidelity.PutVersioning(ctx.S3, name, "Enabled");
        return name;
    }

    private static PutBucketReplicationRequest Rules(string source, string roleArn, string target, string account) => new()
    {
        BucketName = source,
        Configuration = new ReplicationConfiguration
        {
            Role = roleArn,
            Rules =
            [
                new ReplicationRule
                {
                    Id = "to-target",
                    Priority = 1,
                    Status = ReplicationRuleStatus.Enabled,
                    Filter = new ReplicationRuleFilter { Prefix = "docs/" },
                    DeleteMarkerReplication = new DeleteMarkerReplication { Status = DeleteMarkerReplicationStatus.Disabled },
                    Destination = new ReplicationDestination { BucketArn = $"arn:aws:s3:::{target}", AccountId = account },
                },
            ],
        },
    };

    /// <summary>Send the first write naming the new role, retrying only while S3 cannot use it yet.</summary>
    private static async Task PutWhileRoleSettles(FidelityContext ctx, Func<Task> call)
    {
        var limit = Math.Max(15.0, Math.Min(90.0, ctx.TimeLeftSeconds - 60.0));
        var clock = FidelityTime.StartNew();
        var pause = 1.0;
        for (var attempt = 1; attempt <= 8; attempt++)
        {
            var error = await FidelityContext.CaptureError(call);
            if (error is null)
            {
                return;
            }

            if (error.Code is not { } code || !RoleNotReady.Contains(code))
            {
                throw error.Exception;
            }

            if (attempt == 8 || clock.Elapsed.TotalSeconds + pause > limit)
            {
                throw Fail($"S3 still answered {Py.Repr(error.Code)} for the new replication role after {attempt} attempts");
            }

            await ctx.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 2, 16.0);
        }
    }

    /// <summary>Poll GetBucketReplication until the rule's destination names <paramref name="wantAccount"/>.</summary>
    private static async Task<ReplicationDestination> StoredDestination(FidelityContext ctx, IAmazonS3 s3, string bucket, string wantAccount)
    {
        var limit = Math.Max(10.0, Math.Min(60.0, ctx.TimeLeftSeconds - 30.0));
        var clock = FidelityTime.StartNew();
        string? last = null;
        while (true)
        {
            var (answer, error) = await FidelityContext.Capture(() => s3.GetBucketReplicationAsync(new GetBucketReplicationRequest { BucketName = bucket }));
            if (error is not null)
            {
                last = Py.Repr(error.Code);
            }
            else
            {
                var rules = answer!.Configuration?.Rules ?? [];
                last = $"{rules.Count} rule(s): " + string.Join(", ", rules.Select(r => ReplicationReadBack.DestinationRepr(r.Destination)));
                if (rules.Count == 1 && rules[0].Destination.AccountId == wantAccount)
                {
                    return rules[0].Destination;
                }
            }

            if (clock.Elapsed.TotalSeconds > limit)
            {
                throw Fail($"stored replication never showed the expected rule; last {last}");
            }

            await ctx.Delay(TimeSpan.FromSeconds(1));
        }
    }
}
