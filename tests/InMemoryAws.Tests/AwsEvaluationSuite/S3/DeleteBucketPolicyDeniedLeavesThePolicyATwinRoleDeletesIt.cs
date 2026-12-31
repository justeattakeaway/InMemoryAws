// Translated from behavioral/s3/check_delete_bucket_policy_denied_leaves_the_policy_a_twin_role_deletes_it.py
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

/// <summary>s3.delete-bucket-policy-denied-leaves-the-policy-a-twin-role-deletes-it</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteBucketPolicyDeniedLeavesThePolicyATwinRoleDeletesIt
{
    /// <summary>
    /// A role allowed only to read a bucket policy is refused DeleteBucketPolicy and leaves the policy
    /// intact; a twin role provisioned with the delete permission at the same time deletes it, pinning the
    /// refusal to the missing permission rather than the bucket or the policy.
    /// </summary>
    [Test]
    [DisplayName("s3.delete-bucket-policy-denied-leaves-the-policy-a-twin-role-deletes-it")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var iam = ctx.Iam;
        var bucket = await NewBucket(ctx, s3);

        JsonNode? policyDoc = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Sid"] = "AllowRootFullControl",
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{ctx.Account}:root" },
                ["Action"] = "s3:GetObject",
                ["Resource"] = $"arn:aws:s3:::{bucket}/*",
            }),
        };
        await s3.PutBucketPolicyAsync(new PutBucketPolicyRequest { BucketName = bucket, Policy = Dumps(policyDoc) });

        var bucketArn = $"arn:aws:s3:::{bucket}";
        var (roArn, roName) = await SpunUpRole(
            ctx,
            iam,
            "sim2real-delpol-ro-",
            new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:GetBucketPolicy", ["Resource"] = bucketArn }));
        var (rwArn, rwName) = await SpunUpRole(
            ctx,
            iam,
            "sim2real-delpol-rw-",
            new JsonArray(
                new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:GetBucketPolicy", ["Resource"] = bucketArn },
                new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:DeleteBucketPolicy", ["Resource"] = bucketArn }));

        var roSession = FidelityContext.UniqueName("sess-ro-");
        var roClient = ctx.S3Client(credentials: await AssumedCreds(ctx, roArn, roSession));

        // Beat 1: positive control — the read-only role can read the policy it cannot delete.
        var readBack = await RetryOnPropagation(() => roClient.GetBucketPolicyAsync(new GetBucketPolicyRequest { BucketName = bucket }));
        Ensure(
            Py.Equal(JsonNode.Parse(readBack.Policy), policyDoc),
            $"GetBucketPolicy under the read-only role returned {Py.Repr(readBack.Policy)}, expected the policy just put");

        // Beat 2: break exactly DeleteBucketPolicy and assert the specific denial.
        var (code, message) = await Denied(() => roClient.DeleteBucketPolicyAsync(new DeleteBucketPolicyRequest { BucketName = bucket }));
        var expectedMessage = $"User: arn:aws:sts::{ctx.Account}:assumed-role/{roName}/{roSession} is not authorized to perform: s3:DeleteBucketPolicy on resource: \"{bucketArn}\" because no identity-based policy allows the s3:DeleteBucketPolicy action";
        Ensure(code == "AccessDenied", $"DeleteBucketPolicy under the read-only role answered {Py.Repr(code)}");
        Ensure(message == expectedMessage, $"expected {Py.Repr(expectedMessage)}, got {Py.Repr(message)}");

        // Beat 3: the effect is absent — an independent read (the main session) sees the policy
        // untouched by the denied attempt.
        var stillThere = await s3.GetBucketPolicyAsync(new GetBucketPolicyRequest { BucketName = bucket });
        Ensure(
            Py.Equal(JsonNode.Parse(stillThere.Policy), policyDoc),
            $"the bucket policy changed after a denied DeleteBucketPolicy: {Py.Repr(stillThere.Policy)}");

        // Beat 4/5: the twin role, provisioned with the delete permission from the start, performs
        // the identical delete successfully — pinning the refusal to the missing permission alone.
        var rwSession = FidelityContext.UniqueName("sess-rw-");
        var rwClient = ctx.S3Client(credentials: await AssumedCreds(ctx, rwArn, rwSession));
        await RetryOnPropagation(() => rwClient.DeleteBucketPolicyAsync(new DeleteBucketPolicyRequest { BucketName = bucket }));

        // Beat 6: an independent read confirms the policy is gone.
        var goneCode = (await S3Fidelity.RawError(ctx, "GET", $"/{bucket}?policy", "expected the call to be denied, but it succeeded")).Code;
        Ensure(
            goneCode == "NoSuchBucketPolicy",
            $"GetBucketPolicy after the twin role's delete returned {Py.Repr(goneCode)}, expected NoSuchBucketPolicy");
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
        var name = FidelityContext.UniqueName("sim2real-delpol-");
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
    /// A role this account's root can assume, carrying one inline policy. Returns (role_arn, role_name);
    /// teardown is registered.
    /// </summary>
    private static async Task<(string, string)> SpunUpRole(FidelityContext ctx, AmazonIdentityManagementServiceClient iam, string namePrefix, JsonNode? statements)
    {
        var roleName = FidelityContext.UniqueName(namePrefix);
        var policyName = $"{roleName}-perms";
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
        var created = await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = roleName, AssumeRolePolicyDocument = Dumps(trust) });
        ctx.OnCleanup(() => RemoveRole(iam, roleName, policyName));
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = roleName,
            PolicyName = policyName,
            PolicyDocument = Dumps(new JsonObject { ["Version"] = "2012-10-17", ["Statement"] = statements?.DeepClone() }),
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
}
