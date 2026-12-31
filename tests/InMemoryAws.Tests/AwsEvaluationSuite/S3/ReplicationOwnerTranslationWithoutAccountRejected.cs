// Translated from behavioral/s3/check_replication_owner_translation_without_account_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.replication-owner-translation-without-account-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ReplicationOwnerTranslationWithoutAccountRejected
{
    private const string Check = "replication-owner-translation-without-account-rejected";
    private const string MissingAccountMessage = "Account must be specified if the Owner in AccessControlTranslation has a value";

    // What S3 answers while a just-created role cannot yet be used for replication.
    private static readonly string[] RolePendingCodes = ["AccessDenied", "MalformedPolicy"];

    /// <summary>
    /// A replication rule that translates replica ownership must name the destination Account:
    /// without it the rule is refused, with the owner's account it is stored and reads back.
    /// </summary>
    [Test]
    [DisplayName("s3.replication-owner-translation-without-account-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;

        // The check creates an IAM role (and its inline policy) only to name it here; the cloud checks no role it doesn't have.
        var roleArn = ctx.RoleArn(FidelityContext.UniqueName("sim2real-act-role-"));
        var origin = await MakeVersioned(ctx, s3, "sim2real-act-src-");
        var replica = await MakeVersioned(ctx, s3, "sim2real-act-dst-");

        await StoreOnceRoleUsable(ctx, () => S3Fidelity.PutReplication(s3, origin, roleArn, Rule(replica, ctx.Account)));
        var kept = await ReadDestination(ctx, s3, origin);
        Ensure(
            kept.AccountId == ctx.Account && kept.AccessControlTranslation?.Owner?.Value == "Destination",
            $"stored destination lacks the account or translation: {Describe(kept)}");

        var refused = await S3Fidelity.Error(
            () => S3Fidelity.PutReplication(s3, origin, roleArn, Rule(replica, null)),
            "expected S3 to refuse the configuration, it answered successfully");
        var got = (refused.Code, refused.Message);
        var want = ("InvalidRequest", MissingAccountMessage);
        Ensure(got == want, $"owner translation without Account: expected {S3Fidelity.Repr(want)}, got {S3Fidelity.Repr(got)}");

        var still = await ReadDestination(ctx, s3, origin);
        Ensure(Describe(still) == Describe(kept), $"the refused write replaced the stored destination with {Describe(still)}");
    }

    private static string Describe(ReplicationDestination destination) =>
        $"{{'Bucket': {Py.Repr(destination.BucketArn)}, 'Account': {Py.Repr(destination.AccountId)}, " +
        $"'AccessControlTranslation': {{'Owner': {Py.Repr(destination.AccessControlTranslation?.Owner?.Value)}}}, " +
        $"'StorageClass': {Py.Repr(destination.StorageClass?.Value)}}}";

    private static ReplicationRule Rule(string replica, string? account) => new()
    {
        Id = "owner-override",
        Priority = 7,
        Status = ReplicationRuleStatus.Enabled,
        Filter = new ReplicationRuleFilter { Prefix = "reports/" },
        DeleteMarkerReplication = new DeleteMarkerReplication { Status = DeleteMarkerReplicationStatus.Disabled },
        Destination = new ReplicationDestination
        {
            BucketArn = $"arn:aws:s3:::{replica}",
            AccessControlTranslation = new AccessControlTranslation { Owner = OwnerOverride.Destination },
            AccountId = account,
        },
    };

    private static async Task<string> MakeVersioned(FidelityContext ctx, IAmazonS3 s3, string prefix)
    {
        var name = await S3Fidelity.CreateBucket(ctx, prefix, tags: [new Tag { Key = "sim2real", Value = Check }]);
        await S3Fidelity.PutVersioning(s3, name, "Enabled");
        return name;
    }

    /// <summary>Run <paramref name="write"/> until S3 accepts the fresh role, retrying only its pending-role answers.</summary>
    private static async Task StoreOnceRoleUsable(FidelityContext ctx, Func<Task> write)
    {
        var stop = Math.Max(15.0, Math.Min(90.0, ctx.TimeLeftSeconds - 60.0));
        var clock = FidelityTime.StartNew();
        var wait = 1.0;
        for (var tries = 1; tries < 9; tries++)
        {
            var error = await FidelityContext.CaptureError(write);
            if (error is null)
            {
                return;
            }

            if (!RolePendingCodes.Contains(error.Code))
            {
                throw error.Exception;
            }

            if (tries == 8 || clock.Elapsed.TotalSeconds + wait > stop)
            {
                throw Fail($"after {tries} tries S3 still refused the new role with {Py.Repr(error.Code)}");
            }

            await ctx.Delay(TimeSpan.FromSeconds(wait));
            wait = Math.Min(wait * 2, 16.0);
        }
    }

    /// <summary>The single stored rule's Destination, polled until it carries an owner translation.</summary>
    private static async Task<ReplicationDestination> ReadDestination(FidelityContext ctx, IAmazonS3 s3, string bucket)
    {
        var stop = Math.Max(10.0, Math.Min(60.0, ctx.TimeLeftSeconds - 30.0));
        var clock = FidelityTime.StartNew();
        string? seen = null;
        while (true)
        {
            var (response, error) = await FidelityContext.Capture(
                () => s3.GetBucketReplicationAsync(new GetBucketReplicationRequest { BucketName = bucket }));
            if (response is not null)
            {
                var rules = response.Configuration?.Rules ?? [];
                seen = $"{rules.Count} rule(s)";
                if (rules.Count == 1 && rules[0].Destination.AccessControlTranslation is not null)
                {
                    return rules[0].Destination;
                }
            }
            else
            {
                seen = error!.Code;
            }

            if (clock.Elapsed.TotalSeconds > stop)
            {
                throw Fail($"no stored rule with an owner translation; last read {Py.Repr(seen)}");
            }

            await ctx.Delay(TimeSpan.FromSeconds(1));
        }
    }
}
