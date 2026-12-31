// Translated from behavioral/s3/check_s3crr_replication_fails_visibly_when_the_role_cannot_write_the_destination.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;
using S3Tag = Amazon.S3.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3crr-replication-fails-visibly-when-the-role-cannot-write-the-destination</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3crrReplicationFailsVisiblyWhenTheRoleCannotWriteTheDestination
{
    private const string Check = "s3crr-replication-fails-visibly-when-the-role-cannot-write-the-destination";

    private const double ArrivalTimeoutS = 240.0;
    private const double StatusTimeoutS = 240.0;
    private const double HoldFloorS = 25.0;
    private const double HoldCapS = 60.0;

    private static readonly List<string> DestWriteActions = ["s3:ReplicateObject", "s3:ReplicateDelete", "s3:ReplicateTags"];

    /// <summary>
    /// A role denied s3:ReplicateObject yields ReplicationStatus FAILED and delivers nothing. An
    /// identically wired healthy pair reaches COMPLETED, so FAILED is not a blanket outcome.
    /// </summary>
    [Test]
    [DisplayName("s3.s3crr-replication-fails-visibly-when-the-role-cannot-write-the-destination")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var peer = S3Fidelity.PeerRegion(ctx);
        var peerS3 = ctx.S3Client(region: peer);
        var partition = ctx.CallerArn.Split(':')[1];

        var healthySource = await S3Fidelity.NewVersionedBucket(ctx, s3, ctx.Region, "sim2real-behav-crr-ok-src-", Check);
        var healthyDest = await S3Fidelity.NewVersionedBucket(ctx, peerS3, peer, "sim2real-behav-crr-ok-dst-", Check);
        await S3Fidelity.EnableReplication(
            s3,
            healthySource,
            await ReplicationRole(ctx, partition, healthySource, healthyDest, DestWriteActions),
            RuleTo(partition, healthyDest));

        var brokenSource = await S3Fidelity.NewVersionedBucket(ctx, s3, ctx.Region, "sim2real-behav-crr-bad-src-", Check);
        var brokenDest = await S3Fidelity.NewVersionedBucket(ctx, peerS3, peer, "sim2real-behav-crr-bad-dst-", Check);
        // The one difference: this role may delete and tag at the destination but not WRITE an object
        // there. Everything else — trust policy, source-side reads, rule, region pair — is identical.
        await S3Fidelity.EnableReplication(
            s3,
            brokenSource,
            await ReplicationRole(ctx, partition, brokenSource, brokenDest, DestWriteActions.Where(a => a != "s3:ReplicateObject").ToList()),
            RuleTo(partition, brokenDest));

        var key = "crr/subject.bin";
        var healthyBody = S3Fidelity.RepeatedBody(FidelityContext.UniqueName("healthy-"), 32);
        var brokenBody = S3Fidelity.RepeatedBody(FidelityContext.UniqueName("broken-"), 32);
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = healthySource, Key = key, InputStream = new MemoryStream(healthyBody) });
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = brokenSource, Key = key, InputStream = new MemoryStream(brokenBody) });

        // --- Positive control: the healthy pair replicates and says COMPLETED.
        var started = FidelityTime.Monotonic();
        await S3Fidelity.PollUntil(
            () => S3Fidelity.Try(() => peerS3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = healthyDest, Key = key })),
            code => code == S3Fidelity.Succeeded,
            TimeSpan.FromSeconds(ArrivalTimeoutS),
            TimeSpan.FromSeconds(5.0),
            last => $"waited {ArrivalTimeoutS:F0}s for the control object {Py.Repr(key)} to replicate from {healthySource} into {healthyDest} in {peer} and it never happened; last observation: {Py.Repr(last)}");
        var latencyS = FidelityTime.Monotonic() - started;
        // The absence window is sized from the measured delivery latency, clamped, not a fixed sleep.
        var holdS = Math.Min(Math.Max(2.0 * latencyS, HoldFloorS), HoldCapS);
        var landed = await S3Fidelity.GetBytes(peerS3, healthyDest, key);
        Ensure(
            S3Fidelity.Sha256(landed) == S3Fidelity.Sha256(healthyBody),
            $"the control replica in {healthyDest} is {landed.Length} bytes and does not match its {healthyBody.Length}-byte source body");
        var healthyStatus = await S3Fidelity.PollUntil(
            async () => (await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = healthySource, Key = key })).ReplicationStatus?.Value,
            status => status == "COMPLETED",
            TimeSpan.FromSeconds(StatusTimeoutS),
            TimeSpan.FromSeconds(5.0),
            last => $"waited {StatusTimeoutS:F0}s for the control object in {healthySource} to report ReplicationStatus COMPLETED (its replica was readable in {peer} after {latencyS:F1}s) and it never happened; last observation: {Py.Repr(last)}");
        Ensure(healthyStatus == "COMPLETED", $"the control object reports ReplicationStatus {Py.Repr(healthyStatus)}, expected 'COMPLETED'");

        // --- The broken pair: the source itself admits the replication failed.
        var brokenStatus = await S3Fidelity.PollUntil(
            async () => (await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = brokenSource, Key = key })).ReplicationStatus?.Value,
            status => status == "FAILED",
            TimeSpan.FromSeconds(StatusTimeoutS),
            TimeSpan.FromSeconds(5.0),
            last => $"waited {StatusTimeoutS:F0}s for the object in {brokenSource}, whose role cannot s3:ReplicateObject into {brokenDest}, to report ReplicationStatus FAILED (the control pair reached COMPLETED on identical wiring in {latencyS:F1}s) and it never happened; last observation: {Py.Repr(last)}");
        Ensure(
            brokenStatus == "FAILED",
            $"the object whose replication role cannot write the destination reports ReplicationStatus {Py.Repr(brokenStatus)}, expected 'FAILED' \u2014 a status that never reports failure tells an operator nothing about unreplicated data");

        // --- And nothing was delivered: two observables, held for a window measured on the control.
        await S3Fidelity.HoldAbsent(
            peerS3,
            brokenDest,
            key,
            "crr/",
            TimeSpan.FromSeconds(holdS),
            $"the replication role for {brokenSource} is denied s3:ReplicateObject on {brokenDest}, and the source object already reports ReplicationStatus FAILED; the control pair delivered in {latencyS:F1}s on identical wiring");
        var stillThere = await S3Fidelity.GetBytes(s3, brokenSource, key);
        Ensure(
            S3Fidelity.Sha256(stillThere) == S3Fidelity.Sha256(brokenBody),
            $"the source object in {brokenSource} is {stillThere.Length} bytes after its replication failed; a failed replication must not disturb the source");
    }

    /// <summary>The one-rule replication configuration both pairs use, so only the ROLE differs.</summary>
    private static ReplicationRule RuleTo(string partition, string dest) =>
        S3Fidelity.Rule("crr-everything", 1, "", $"arn:{partition}:s3:::{dest}");

    /// <summary>
    /// Create (in-check, tagged) the IAM role S3's replication engine assumes; return its ARN.
    /// </summary>
    private static async Task<string> ReplicationRole(FidelityContext ctx, string partition, string source, string dest, List<string> destActions)
    {
        var iam = ctx.Iam;
        var roleName = FidelityContext.UniqueName("sim2real-behav-crr-role-");
        var policyName = "sim2real-behav-crr-policy";
        JsonNode? trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["Service"] = "s3.amazonaws.com" },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        var role = await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = Dumps(trust),
            Tags = [new IamTag { Key = "sim2real:managed", Value = "true" }, new IamTag { Key = "sim2real:check", Value = Check }],
        });
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = roleName,
            PolicyName = policyName,
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(
                    new JsonObject
                    {
                        ["Effect"] = "Allow",
                        ["Action"] = new JsonArray("s3:GetReplicationConfiguration", "s3:ListBucket"),
                        ["Resource"] = new JsonArray((JsonNode?)$"arn:{partition}:s3:::{source}"),
                    },
                    new JsonObject
                    {
                        ["Effect"] = "Allow",
                        ["Action"] = new JsonArray("s3:GetObjectVersionForReplication", "s3:GetObjectVersionAcl", "s3:GetObjectVersionTagging"),
                        ["Resource"] = new JsonArray((JsonNode?)$"arn:{partition}:s3:::{source}/*"),
                    },
                    new JsonObject
                    {
                        ["Effect"] = "Allow",
                        ["Action"] = ToJson(destActions),
                        ["Resource"] = new JsonArray((JsonNode?)$"arn:{partition}:s3:::{dest}/*"),
                    }),
            }),
        });
        ctx.OnCleanup(() => DeleteRole(iam, roleName, policyName));
        return role.Role.Arn;
    }

    /// <summary>
    /// TEARDOWN ONLY — never on an assertion path.
    /// </summary>
    private static async Task DeleteRole(AmazonIdentityManagementServiceClient iam, string roleName, string policyName)
    {
        try
        {
            await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = roleName, PolicyName = policyName });
        }
        catch (AmazonServiceException exc)
        {
            if (exc.ErrorCode != "NoSuchEntity")
            {
                throw;
            }
        }

        await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName });
    }
}
