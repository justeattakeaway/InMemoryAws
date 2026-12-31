// Translated from behavioral/s3/check_put_bucket_encryption_denied_default_unchanged_twin_role_applies_kms.py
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

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-bucket-encryption-denied-default-unchanged-twin-role-applies-kms</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutBucketEncryptionDeniedDefaultUnchangedTwinRoleAppliesKms
{
    private static readonly ServerSideEncryptionConfiguration KmsConfig = new ServerSideEncryptionConfiguration
    {
        ServerSideEncryptionRules =
        [
            new ServerSideEncryptionRule
            {
                ServerSideEncryptionByDefault = new ServerSideEncryptionByDefault { ServerSideEncryptionAlgorithm = ServerSideEncryptionMethod.AWSKMS },
                BucketKeyEnabled = true,
            },
        ],
    };

    /// <summary>
    /// A role allowed only to read a bucket's default encryption is refused PutBucketEncryption and the
    /// bucket's default SSE-S3 configuration stays in place; a twin role provisioned with the permission
    /// applies SSE-KMS, visible only through the independent read.
    /// </summary>
    [Test]
    [DisplayName("s3.put-bucket-encryption-denied-default-unchanged-twin-role-applies-kms")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var iam = ctx.Iam;
        var bucket = await NewBucket(ctx, s3);
        var bucketArn = $"arn:aws:s3:::{bucket}";

        var baseline = Rules(await s3.GetBucketEncryptionAsync(new GetBucketEncryptionRequest { BucketName = bucket }));
        Ensure(
            baseline.Count == 1 && baseline[0].ServerSideEncryptionByDefault.ServerSideEncryptionAlgorithm.Value == "AES256",
            $"a freshly created bucket's default encryption was {Py.Repr(baseline)}, expected one AES256 rule");

        var (roArn, roName) = await RoleWithActions(
            ctx,
            iam,
            "sim2real-putenc-ro-",
            new JsonArray((JsonNode?)"s3:GetEncryptionConfiguration"),
            bucketArn);
        var (rwArn, rwName) = await RoleWithActions(
            ctx,
            iam,
            "sim2real-putenc-rw-",
            new JsonArray("s3:GetEncryptionConfiguration", "s3:PutEncryptionConfiguration"),
            bucketArn);

        var roSession = FidelityContext.UniqueName("sess-ro-");
        var roClient = ctx.S3Client(credentials: await AssumedCreds(ctx, roArn, roSession));

        // Beat 1: positive control — the read-only role sees the same default the main session does.
        var roRead = await RetryOnPropagation(async () => Rules(await roClient.GetBucketEncryptionAsync(new GetBucketEncryptionRequest
        {
            BucketName = bucket,
        })));
        Ensure(Py.Equal(roRead, baseline), $"the read-only role saw {Py.Repr(roRead)}, expected the same {Py.Repr(baseline)}");

        // Beat 2: break exactly PutBucketEncryption and assert the specific denial.
        var (code, message) = await Denied(() => roClient.PutBucketEncryptionAsync(new PutBucketEncryptionRequest
        {
            BucketName = bucket,
            ServerSideEncryptionConfiguration = KmsConfig,
        }));
        var expectedMessage = $"User: arn:aws:sts::{ctx.Account}:assumed-role/{roName}/{roSession} is not authorized to perform: s3:PutEncryptionConfiguration on resource: \"{bucketArn}\" because no identity-based policy allows the s3:PutEncryptionConfiguration action";
        Ensure(code == "AccessDenied", $"PutBucketEncryption under the read-only role answered {Py.Repr(code)}");
        Ensure(message == expectedMessage, $"expected {Py.Repr(expectedMessage)}, got {Py.Repr(message)}");

        // Beat 3: the effect is absent — an independent read (the main session) still sees the
        // untouched default, not the KMS configuration the denied call tried to apply.
        var unchanged = Rules(await s3.GetBucketEncryptionAsync(new GetBucketEncryptionRequest { BucketName = bucket }));
        Ensure(Py.Equal(unchanged, baseline), $"the bucket's default encryption changed to {Py.Repr(unchanged)} after a denied PutBucketEncryption");

        // Beat 4/5: the twin role, provisioned with the permission from the start, applies SSE-KMS.
        var rwSession = FidelityContext.UniqueName("sess-rw-");
        var rwClient = ctx.S3Client(credentials: await AssumedCreds(ctx, rwArn, rwSession));
        await RetryOnPropagation(() => rwClient.PutBucketEncryptionAsync(new PutBucketEncryptionRequest
        {
            BucketName = bucket,
            ServerSideEncryptionConfiguration = KmsConfig,
        }));

        // Beat 6: an independent read confirms the new default, applied only by the permitted role.
        var after = Rules(await s3.GetBucketEncryptionAsync(new GetBucketEncryptionRequest { BucketName = bucket }));
        Ensure(after.Count == 1, $"expected exactly one rule after the twin role's put, got {Py.Repr(after)}");
        var applied = after[0].ServerSideEncryptionByDefault;
        Ensure(
            applied.ServerSideEncryptionAlgorithm.Value == "aws:kms",
            $"default encryption after the twin role's PutBucketEncryption was {Py.Repr(applied)}, expected aws:kms");
        Ensure(after[0].BucketKeyEnabled == true, $"expected BucketKeyEnabled, got {Py.Repr(after[0])}");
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

    private static async Task<string> NewBucket(FidelityContext ctx, AmazonS3Client s3)
    {
        var name = FidelityContext.UniqueName("sim2real-putenc-");
        var paramsValue = new PutBucketRequest { BucketName = name };

        if (ctx.Region != "us-east-1")
        {
            paramsValue.BucketRegionName = ctx.Region;
        }

        await s3.PutBucketAsync(paramsValue);
        ctx.OnCleanup(() => DeleteBucket(s3, name));
        return name;
    }

    private static async Task RemoveRole(AmazonIdentityManagementServiceClient iam, string roleName, string policyName)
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

    /// <summary>
    /// A role this account's root can assume, holding exactly `actions` on `bucket_arn`. Returns (role_arn,
    /// role_name); teardown is registered.
    /// </summary>
    private static async Task<(string, string)> RoleWithActions(FidelityContext ctx, AmazonIdentityManagementServiceClient iam, string namePrefix, JsonNode? actions, string bucketArn)
    {
        var roleName = FidelityContext.UniqueName(namePrefix);
        var policyName = $"{roleName}-perms";
        var trust = Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{ctx.Account}:root" },
                ["Action"] = "sts:AssumeRole",
            }),
        });
        var created = await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = roleName, AssumeRolePolicyDocument = trust });
        ctx.OnCleanup(() => RemoveRole(iam, roleName, policyName));
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = roleName,
            PolicyName = policyName,
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = actions?.DeepClone(), ["Resource"] = bucketArn }),
            }),
        });
        return (created.Role.Arn, roleName);
    }

    /// <summary>
    /// Temp credential kwargs for `role_arn`; retries while the role's trust propagates.
    /// </summary>
    private static async Task<AWSCredentials> AssumedCreds(FidelityContext ctx, string roleArn, string sessionName, int attempts = 15, double delayS = 3.0)
    {
        var sts = ctx.Sts;
        AmazonServiceException? lastExc = null;

        foreach (var _ in Enumerable.Range(0, attempts))
        {
            try
            {
                var creds = (await sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = sessionName })).Credentials;
                return creds;
            }
            catch (AmazonServiceException exc)
            {
                lastExc = exc;
                await FidelityTime.Delay(TimeSpan.FromSeconds(delayS));
            }
        }

        throw lastExc!;
    }

    /// <summary>
    /// Retries ONLY the AccessDenied a just-assumed role's inline policy has not yet propagated; a call
    /// this check expects to succeed, never one it expects to fail.
    /// </summary>
    private static async Task<T> RetryOnPropagation<T>(Func<Task<T>> fn, int attempts = 15, double delayS = 3.0)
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
                if (exc.ErrorCode == "AccessDenied")
                {
                    lastExc = exc;
                    await FidelityTime.Delay(TimeSpan.FromSeconds(delayS));
                    continue;
                }

                throw;
            }
        }

        throw lastExc!;
    }

    /// <summary>
    /// (Code, Message) of the ClientError `fn` raises; an unexpected success raises instead.
    /// </summary>
    private static Task<(string Code, string Message)> Denied<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected the call to be denied, but it succeeded: {Py.Repr(result)}");

    private static List<ServerSideEncryptionRule> Rules(GetBucketEncryptionResponse resp)
    {
        return resp.ServerSideEncryptionConfiguration.ServerSideEncryptionRules;
    }
}
