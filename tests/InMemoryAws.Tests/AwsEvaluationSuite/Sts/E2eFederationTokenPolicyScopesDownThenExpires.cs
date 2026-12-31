// Translated from behavioral/sts/check_e2e_federation_token_policy_scopes_down_then_expires.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Net;
using System.Text.Json.Nodes;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.e2e-federation-token-policy-scopes-down-then-expires</summary>
[Category("AwsEvaluationSuite")]
public sealed class E2eFederationTokenPolicyScopesDownThenExpires
{
    /// <summary>
    /// A federation token's effective permissions are the policy given.
    /// </summary>
    [Test]
    [DisplayName("sts.e2e-federation-token-policy-scopes-down-then-expires")]
    [KnownFidelityGap(FidelityGap.IamEnforcement, "S3 does not apply the caller's IAM policies: a federated session creates a bucket its session policy does not allow")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sts = ctx.Sts;

        var callerArn = (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Arn;

        if (callerArn.Contains(":assumed-role/", StringComparison.Ordinal) || callerArn.Contains(":federated-user/", StringComparison.Ordinal))
        {
            throw Fail(
                $"GetFederationToken requires long-term IAM user (or root) credentials; the current caller ({callerArn}) is a temporary/federated session");
        }

        var bucketName = FidelityContext.UniqueName("sim2real-behav-fed-");
        ctx.OnCleanup(() => DeleteBucketIfExists(ctx.S3, bucketName));

        JsonNode? policyDoc = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:ListAllMyBuckets", ["Resource"] = "*" }),
        };
        var fedName = FidelityContext.UniqueName("sim2real-fed-");
        var resp = await sts.GetFederationTokenAsync(new GetFederationTokenRequest
        {
            Name = fedName,
            Policy = Dumps(policyDoc),
            DurationSeconds = 900,
        });
        var creds = resp.Credentials;
        var fedUserArn = resp.FederatedUser.Arn;
        Ensure(
            fedUserArn.EndsWith($"federated-user/{fedName}", StringComparison.Ordinal),
            $"FederatedUser.Arn must end in federated-user/{fedName}; got {Py.Repr(fedUserArn)}");

        var fedS3 = ctx.S3Client(credentials: creds);

        // Allowed action succeeds.
        var listed = await fedS3.ListBucketsAsync(new ListBucketsRequest());
        Ensure(
            listed.HttpStatusCode == HttpStatusCode.OK,
            $"s3:ListAllMyBuckets is granted by the session policy, so ListBuckets must succeed; got {Py.Repr(listed)}");

        // Disallowed action (not in the scoping policy) is denied.
        var createKwargs = new PutBucketRequest { BucketName = bucketName };

        if (ctx.Region != "us-east-1")
        {
            // us-east-1 is CreateBucket's own historical default region: the S3 API rejects an
            // explicit LocationConstraint for it, so the literal here is the API's quirk, not a
            // hardcoded test region.
            createKwargs.BucketRegionName = ctx.Region;
        }

        var (code, message) = await ClientError(() => fedS3.PutBucketAsync(createKwargs));
        Ensure(
            code == "AccessDenied",
            $"s3:CreateBucket is absent from the session policy, so it must be refused with exactly AccessDenied; got {Py.Repr(code)}");
        Ensure(
            message == $"User: {fedUserArn} is not authorized to perform: s3:CreateBucket on resource: \"arn:aws:s3:::{bucketName}\" because no session policy allows the s3:CreateBucket action",
            message);

        // Effect absent: the bucket the denied call tried to create does not exist.
        var adminNames = ((await ctx.S3.ListBucketsAsync(new ListBucketsRequest())).Buckets ?? []).Select(b => b.BucketName).ToList();
        Ensure(
            !adminNames.Contains(bucketName),
            $"the denied CreateBucket must have had no effect, but {Py.Repr(bucketName)} is in the admin account's bucket list {Py.Repr(adminNames)}");
    }

    /// <summary>
    /// The (code, message) of the ClientError `fn` raises; an unexpected success fails loudly.
    /// </summary>
    private static Task<(string Code, string Message)> ClientError(Func<Task> fn) =>
        IamFidelity.Error(fn, "the call succeeded where AWS refuses it");

    private static async Task DeleteBucketIfExists(AmazonS3Client s3, string bucketName)
    {
        try
        {
            await s3.DeleteBucketAsync(new DeleteBucketRequest { BucketName = bucketName });
        }
        catch (AmazonServiceException e)
        {
            if (e.ErrorCode != "NoSuchBucket")
            {
                throw;
            }
        }
    }
}
