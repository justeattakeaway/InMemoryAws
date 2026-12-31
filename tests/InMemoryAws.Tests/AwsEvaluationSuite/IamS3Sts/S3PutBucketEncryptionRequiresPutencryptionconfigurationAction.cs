// Translated from behavioral/iam__s3__sts/check_s3_put_bucket_encryption_requires_putencryptionconfiguration_action.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.IamS3Sts;

/// <summary>iam__s3__sts.s3-put-bucket-encryption-requires-putencryptionconfiguration-action</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3PutBucketEncryptionRequiresPutencryptionconfigurationAction
{
    // A new bucket already defaults to SSE-S3 (AES256), so the allowed write switches the default to
    // SSE-KMS with the AWS managed key and the refused write tries to switch it back.
    private static readonly ServerSideEncryptionConfiguration KmsConfig = SseConfig("aws:kms");
    private static readonly ServerSideEncryptionConfiguration Aes256Config = SseConfig("AES256");

    private static ServerSideEncryptionConfiguration SseConfig(string algorithm) => new()
    {
        ServerSideEncryptionRules = [new ServerSideEncryptionRule { ServerSideEncryptionByDefault = new ServerSideEncryptionByDefault { ServerSideEncryptionAlgorithm = algorithm } }],
    };

    private static readonly (string, string) KeyNotYet = ("InvalidAccessKeyId", "The AWS Access Key Id you provided does not exist in our records.");

    /// <summary>
    /// PutBucketEncryption is authorized by the s3:PutEncryptionConfiguration IAM action, not by an
    /// identity-policy statement naming the operation name s3:PutBucketEncryption literally.
    /// </summary>
    [Test]
    [DisplayName("iam__s3__sts.s3-put-bucket-encryption-requires-putencryptionconfiguration-action")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var iam = ctx.Iam;
        var bucket = await NewBucket(ctx, s3);
        var got = await SseAlgorithm(s3, bucket);
        Ensure(got == "AES256", $"a new bucket's default SSEAlgorithm is {Py.Repr(got)}; expected 'AES256'");

        var (allowedArn, allowedName) = await CreateAssumableRole(ctx, iam, "sim2real-behav-penc-allow-", bucket, "s3:PutEncryptionConfiguration");
        var (deniedArn, deniedName) = await CreateAssumableRole(ctx, iam, "sim2real-behav-penc-deny-", bucket, "s3:PutBucketEncryption");

        var allowedSession = FidelityContext.UniqueName("sess-allow-");
        var allowedClient = await AssumeRoleClient(ctx, allowedArn, allowedSession);

        // --- Positive control: the role granted the real IAM action name can call the operation.
        await AccessDeniedRetry(() => allowedClient.PutBucketEncryptionAsync(new PutBucketEncryptionRequest
        {
            BucketName = bucket,
            ServerSideEncryptionConfiguration = KmsConfig,
        }));
        got = await SseAlgorithm(s3, bucket);
        Ensure(
            got == "aws:kms",
            $"GetBucketEncryption's SSEAlgorithm is {Py.Repr(got)} after the allowed role's PutBucketEncryption; expected 'aws:kms'");

        var deniedSession = FidelityContext.UniqueName("sess-deny-");
        var deniedClient = await AssumeRoleClient(ctx, deniedArn, deniedSession);

        var expectedMessage = $"User: arn:aws:sts::{ctx.Account}:assumed-role/{deniedName}/{deniedSession} is not authorized to perform: s3:PutEncryptionConfiguration on resource: \"arn:aws:s3:::{bucket}\" because no identity-based policy allows the s3:PutEncryptionConfiguration action";
        var (code, message) = await Error(() => deniedClient.PutBucketEncryptionAsync(new PutBucketEncryptionRequest
        {
            BucketName = bucket,
            ServerSideEncryptionConfiguration = Aes256Config,
        }));
        Ensure(
            code == "AccessDenied",
            $"the role granted only the operation-named action s3:PutBucketEncryption got {Py.Repr(code)}; expected AccessDenied");
        Ensure(message == expectedMessage, $"expected message {Py.Repr(expectedMessage)}, got {Py.Repr(message)}");

        // The denied call left the configuration from the allowed role's write untouched.
        got = await SseAlgorithm(s3, bucket);
        Ensure(
            got == "aws:kms",
            $"GetBucketEncryption's SSEAlgorithm is {Py.Repr(got)} after the refused call; expected the prior 'aws:kms' to be unchanged");
    }

    /// <summary>
    /// Create a uniquely-named bucket and register its teardown; return its name.
    /// </summary>
    private static async Task<string> NewBucket(FidelityContext ctx, AmazonS3Client s3)
    {
        var name = FidelityContext.UniqueName("sim2real-behav-penc-");
        var paramsValue = new PutBucketRequest { BucketName = name };

        if (ctx.Region != "us-east-1")
        {
            paramsValue.BucketRegionName = ctx.Region;
        }

        await s3.PutBucketAsync(paramsValue);
        ctx.OnCleanup(() => DeleteBucket(s3, name));
        return name;
    }

    private static async Task DeleteBucket(AmazonS3Client s3, string bucket)
    {
        try
        {
            await s3.DeleteBucketAsync(new DeleteBucketRequest { BucketName = bucket });
        }
        catch (AmazonServiceException exc)
        {
            if (exc.ErrorCode != "NoSuchBucket")
            {
                throw;
            }
        }
    }

    private static Func<Task> DeleteRole(AmazonIdentityManagementServiceClient iam, string roleName, string policyName)
    {
        async Task RunUndo()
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

            try
            {
                await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName });
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "NoSuchEntity")
                {
                    throw;
                }
            }
        }

        return RunUndo;
    }

    /// <summary>
    /// Create a role, trusted by this account's root, with an inline policy granting `action` on `bucket`.
    /// Returns (role_arn, role_name); teardown is registered.
    /// </summary>
    private static async Task<(string, string)> CreateAssumableRole(FidelityContext ctx, AmazonIdentityManagementServiceClient iam, string rolePrefix, string bucket, string action)
    {
        var roleName = FidelityContext.UniqueName(rolePrefix);
        JsonNode? trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{ctx.Account}:root" },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        var policyName = $"{roleName}-perms";
        var resp = await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = roleName, AssumeRolePolicyDocument = Dumps(trust) });
        ctx.OnCleanup(DeleteRole(iam, roleName, policyName));
        var roleArn = resp.Role.Arn;
        JsonNode? permissionPolicy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = action, ["Resource"] = $"arn:aws:s3:::{bucket}" }),
        };
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = roleName,
            PolicyName = policyName,
            PolicyDocument = Dumps(permissionPolicy),
        });
        return (roleArn, roleName);
    }

    /// <summary>
    /// AssumeRole as `session_name` (retrying while IAM propagates) and return a `service` client built
    /// from the temporary credentials, verified first with a throwaway GetCallerIdentity.
    /// </summary>
    private static async Task<AmazonS3Client> AssumeRoleClient(FidelityContext ctx, string roleArn, string sessionName, int maxAttempts = 12)
    {
        var sts = ctx.Sts;
        Credentials? creds = null;
        AmazonServiceException? lastExc = null;

        foreach (var _ in Enumerable.Range(0, maxAttempts))
        {
            try
            {
                creds = (await sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = sessionName })).Credentials;
                break;
            }
            catch (AmazonServiceException exc)
            {
                lastExc = exc;
                await FidelityTime.Delay(TimeSpan.FromSeconds(2));
            }
        }

        if (creds is null)
        {
            throw lastExc!;
        }

        var credKwargs = creds!;
        var probe = ctx.StsClient(credentials: credKwargs);
        AmazonServiceException? probeExc = null;

        foreach (var _ in Enumerable.Range(0, maxAttempts))
        {
            try
            {
                await probe.GetCallerIdentityAsync(new GetCallerIdentityRequest());
                probeExc = null;
                break;
            }
            catch (AmazonServiceException exc)
            {
                probeExc = exc;
                await FidelityTime.Delay(TimeSpan.FromSeconds(2));
            }
        }

        if (probeExc is not null)
        {
            throw probeExc;
        }

        return ctx.S3Client(credentials: credKwargs);
    }

    /// <summary>
    /// A freshly attached inline policy can lag AssumeRole's own propagation; retry an unexpected
    /// AccessDenied on a call the check expects to SUCCEED, never on one it expects to fail.
    /// </summary>
    private static async Task<PutBucketEncryptionResponse> AccessDeniedRetry(Func<Task<PutBucketEncryptionResponse>> fn, int attempts = 10, double delayS = 3.0)
    {
        AmazonServiceException? lastExc = null;

        foreach (var _ in Enumerable.Range(0, attempts))
        {
            try
            {
                return await fn();
            }
            catch (AmazonServiceException exc)
            {
                lastExc = exc;
                var err = exc;

                if (err.ErrorCode == "AccessDenied" || KeyNotYet == (err.ErrorCode, err.Message))
                {
                    await FidelityTime.Delay(TimeSpan.FromSeconds(delayS));
                    continue;
                }

                throw;
            }
        }

        throw lastExc!;
    }

    /// <summary>
    /// The bucket's default SSEAlgorithm from GetBucketEncryption's first rule.
    /// </summary>
    private static async Task<string> SseAlgorithm(AmazonS3Client s3, string bucket)
    {
        var rules = (await s3.GetBucketEncryptionAsync(new GetBucketEncryptionRequest { BucketName = bucket })).ServerSideEncryptionConfiguration.ServerSideEncryptionRules;
        return rules[0].ServerSideEncryptionByDefault.ServerSideEncryptionAlgorithm.Value;
    }

    /// <summary>
    /// (Error.Code, Error.Message) of the ClientError fn() raises, retrying only while a fresh session's
    /// key is not yet known to S3; an unexpected success fails.
    /// </summary>
    private static async Task<(string, string)> Error(Func<Task<PutBucketEncryptionResponse>> fn, int attempts = 20, double delayS = 3.0)
    {
        foreach (var _ in Enumerable.Range(0, attempts))
        {
            PutBucketEncryptionResponse result = default!;
            try
            {
                result = await fn();
            }
            catch (AmazonServiceException exc)
            {
                var err = exc;
                var pair = (err.ErrorCode, err.Message);

                if (pair != KeyNotYet)
                {
                    return pair;
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(delayS));
                continue;
            }

            throw Fail($"expected the call to be rejected, but it succeeded: {Py.Repr(result)}");
        }

        return KeyNotYet;
    }
}
