// Translated from behavioral/s3/check_s3_oc_default_bucket_as_log_target_rejects_target_grants.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-oc-default-bucket-as-log-target-rejects-target-grants</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3OcDefaultBucketAsLogTargetRejectsTargetGrants
{
    private const string Prefix = "access-logs/";

    private static readonly (string? Code, string? Message) Refused =
        ("AccessControlListNotSupported", "Target grants not allowed for bucket owner enforced buckets");

    /// <summary>
    /// PutBucketLogging with TargetGrants into a default (BucketOwnerEnforced) target bucket is refused,
    /// and accepted once the target enables ACLs. A new bucket's default ownership disables ACLs, so
    /// log-object grants can no longer be expressed on it.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-oc-default-bucket-as-log-target-rejects-target-grants")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        const string check = "s3-oc-default-bucket-as-log-target-rejects-target-grants";
        var source = await S3Fidelity.AclBucket(ctx, "sim2real-oc-logsrc-", check);
        var target = await S3Fidelity.AclBucket(ctx, "sim2real-oc-logtgt-", check);

        // Runs first (LIFO): stop logging before either bucket is emptied and deleted.
        ctx.OnCleanup(() => s3.PutBucketLoggingAsync(new PutBucketLoggingRequest { BucketName = source, LoggingConfig = new S3BucketLoggingConfig() }));
        var rules = await S3Fidelity.OwnershipRules(s3, target);
        Ensure(rules.SequenceEqual(["BucketOwnerEnforced"]), $"the target must carry the default BucketOwnerEnforced rule; got {Py.Repr(rules)}");
        var ownerId = (await s3.GetBucketAclAsync(new GetBucketAclRequest { BucketName = target })).Owner.Id;

        // With ACLs disabled, log delivery is granted through the target's bucket policy.
        var policy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Sid"] = "S3ServerAccessLogsPolicy",
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["Service"] = "logging.s3.amazonaws.com" },
                ["Action"] = "s3:PutObject",
                ["Resource"] = $"arn:aws:s3:::{target}/{Prefix}*",
                ["Condition"] = new JsonObject
                {
                    ["ArnLike"] = new JsonObject { ["aws:SourceArn"] = $"arn:aws:s3:::{source}" },
                    ["StringEquals"] = new JsonObject { ["aws:SourceAccount"] = ctx.Account },
                },
            }),
        };
        await s3.PutBucketPolicyAsync(new PutBucketPolicyRequest { BucketName = target, Policy = policy.ToJsonString() });

        S3BucketLoggingConfig Plain() => new() { TargetBucketName = target, TargetPrefix = Prefix };
        S3BucketLoggingConfig WithGrants()
        {
            var config = Plain();
            config.Grants = [S3Fidelity.UserGrant(ownerId, S3Permission.READ)];
            return config;
        }

        // Positive control: the same target without TargetGrants is accepted.
        await s3.PutBucketLoggingAsync(new PutBucketLoggingRequest { BucketName = source, LoggingConfig = Plain() });
        var got = (await s3.GetBucketLoggingAsync(new GetBucketLoggingRequest { BucketName = source })).BucketLoggingConfig;
        Ensure(
            got.TargetBucketName == target && got.TargetPrefix == Prefix && (got.Grants ?? []).Count == 0,
            $"logging without grants must read back target/prefix and no grants; got {Describe(got)}");

        var refused = await S3Fidelity.ErrorPair(
            () => s3.PutBucketLoggingAsync(new PutBucketLoggingRequest { BucketName = source, LoggingConfig = WithGrants() }),
            "the call succeeded; real AWS rejects it, so there is no error");
        Ensure(
            refused == Refused,
            $"TargetGrants into a BucketOwnerEnforced target must be refused {S3Fidelity.Repr(Refused)}; got {S3Fidelity.Repr(refused)}");
        got = (await s3.GetBucketLoggingAsync(new GetBucketLoggingRequest { BucketName = source })).BucketLoggingConfig;
        Ensure(
            (got.Grants ?? []).Count == 0 && got.TargetBucketName == target,
            $"the refused PUT must leave the grant-less configuration in place; got {Describe(got)}");

        // Restore: enable ACLs on the target, grant log delivery, and repeat the identical PUT.
        await S3Fidelity.PutOwnership(s3, target, "BucketOwnerPreferred");
        await s3.PutBucketAclAsync(new PutBucketAclRequest
        {
            BucketName = target,
            AccessControlPolicy = new S3AccessControlList
            {
                Owner = new Owner { Id = ownerId },
                Grants =
                [
                    S3Fidelity.UserGrant(ownerId, S3Permission.FULL_CONTROL),
                    S3Fidelity.GroupGrant(S3Fidelity.LogDelivery, S3Permission.WRITE),
                    S3Fidelity.GroupGrant(S3Fidelity.LogDelivery, S3Permission.READ_ACP),
                ],
            },
        });
        await s3.PutBucketLoggingAsync(new PutBucketLoggingRequest { BucketName = source, LoggingConfig = WithGrants() });
        got = (await s3.GetBucketLoggingAsync(new GetBucketLoggingRequest { BucketName = source })).BucketLoggingConfig;
        var readGrants = (got.Grants ?? []).Select(g => (g.Grantee?.CanonicalUser == ownerId, g.Permission?.Value)).ToList();
        Ensure(
            got.TargetBucketName == target && readGrants.SequenceEqual([(true, "READ")]),
            "with ACLs enabled the identical PUT must store the one READ grant to the owner; got " +
            $"target match {Py.Repr(got.TargetBucketName == target)}, grants (owner match, permission) {Py.Repr(readGrants)}");
    }

    private static string Describe(S3BucketLoggingConfig? config) =>
        config is null
            ? "None"
            : $"{{'TargetBucket': {Py.Repr(config.TargetBucketName)}, 'TargetPrefix': {Py.Repr(config.TargetPrefix)}, 'TargetGrants': {S3Fidelity.Describe(config.Grants)}}}";
}
