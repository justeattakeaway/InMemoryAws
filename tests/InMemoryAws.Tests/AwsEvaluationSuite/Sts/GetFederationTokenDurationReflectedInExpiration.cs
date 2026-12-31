// Translated from behavioral/sts/check_get_federation_token_duration_reflected_in_expiration.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.get-federation-token-duration-reflected-in-expiration</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetFederationTokenDurationReflectedInExpiration
{
    private const string Check = "get-federation-token-duration-reflected-in-expiration";

    /// <summary>
    /// GetFederationToken Expiration tracks DurationSeconds (900 s and 3600 s land ~2700 s apart), and the
    /// issued credentials authenticate via GetCallerIdentity as the federated user.
    /// </summary>
    [Test]
    [DisplayName("sts.get-federation-token-duration-reflected-in-expiration")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);

        var (userCreds, _) = await IamUserCreds(
            ctx,
            new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Action"] = new JsonArray((JsonNode?)"sts:GetFederationToken"),
                    ["Resource"] = "*",
                }),
            });
        var sts = ctx.StsClient(credentials: userCreds);
        JsonNode? policy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:ListAllMyBuckets", ["Resource"] = "*" }),
        };

        var beforeShort = FidelityTime.UtcNow;
        var shortResp = await sts.GetFederationTokenAsync(new GetFederationTokenRequest
        {
            Name = FidelityContext.UniqueName("sim2real-fed-a-"),
            Policy = Dumps(policy),
            DurationSeconds = 900,
        });
        var afterShort = FidelityTime.UtcNow;
        var shortCreds = shortResp.Credentials;

        var beforeLong = FidelityTime.UtcNow;
        var longResp = await sts.GetFederationTokenAsync(new GetFederationTokenRequest
        {
            Name = FidelityContext.UniqueName("sim2real-fed-b-"),
            Policy = Dumps(policy),
            DurationSeconds = 3600,
        });
        var afterLong = FidelityTime.UtcNow;
        var longCreds = longResp.Credentials;

        var fedClient = StsClientWithCreds(ctx, shortCreds);
        var identity = await fedClient.GetCallerIdentityAsync(new GetCallerIdentityRequest());
        Ensure(
            identity.Arn == shortResp.FederatedUser.Arn,
            $"credentials issued for {Py.Repr(shortResp.FederatedUser.Arn)} resolved to {Py.Repr(identity.Arn)} instead");

        var shortExp = At(shortCreds.Expiration);
        Ensure(
            ((beforeShort.ToUnixTimeMilliseconds() / 1000.0) + 900) - 5 <= (shortExp.ToUnixTimeMilliseconds() / 1000.0) && (shortExp.ToUnixTimeMilliseconds() / 1000.0) <= (afterShort.ToUnixTimeMilliseconds() / 1000.0) + 900 + 5,
            $"900s Expiration {Py.Repr(shortExp)} not within issuance window [{Py.Repr(beforeShort)}, {Py.Repr(afterShort)}] + 900s");

        var longExp = At(longCreds.Expiration);
        Ensure(
            ((beforeLong.ToUnixTimeMilliseconds() / 1000.0) + 3600) - 5 <= (longExp.ToUnixTimeMilliseconds() / 1000.0) && (longExp.ToUnixTimeMilliseconds() / 1000.0) <= (afterLong.ToUnixTimeMilliseconds() / 1000.0) + 3600 + 5,
            $"3600s Expiration {Py.Repr(longExp)} not within issuance window [{Py.Repr(beforeLong)}, {Py.Repr(afterLong)}] + 3600s");

        // A fixed ~900 s answer would pass a single window; the delta proves DurationSeconds is used.
        var observedDelta = (longExp - shortExp).TotalSeconds;
        Ensure(
            2600 <= observedDelta && observedDelta <= 2800,
            $"expected ~2700s more TTL for a 3600s request than a 900s request, got {observedDelta}s");
    }

    private static AmazonSecurityTokenServiceClient StsClientWithCreds(FidelityContext ctx, Credentials creds)
    {
        return ctx.StsClient(credentials: creds);
    }

    /// <summary>
    /// A fresh IAM user's long-term access key (`creds` for ctx.client) and the user's ARN. GetSessionToken
    /// and GetFederationToken require an IAM user's long-term credentials.
    /// </summary>
    private static async Task<(AWSCredentials, string)> IamUserCreds(FidelityContext ctx, JsonNode? policy = null)
    {
        var iam = ctx.Iam;
        var userName = FidelityContext.UniqueName("sim2real-behav-stsuser-");
        var user = (await iam.CreateUserAsync(new CreateUserRequest { UserName = userName, Tags = [new IamTag { Key = "sim2real", Value = Check }] })).User;
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName }));

        if (policy is not null)
        {
            await iam.PutUserPolicyAsync(new PutUserPolicyRequest
            {
                UserName = userName,
                PolicyName = "sim2real-behav-sts",
                PolicyDocument = Dumps(policy),
            });
            ctx.OnCleanup(() => iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = userName, PolicyName = "sim2real-behav-sts" }));
        }

        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = userName })).AccessKey;
        var keyId = key.AccessKeyId;
        ctx.OnCleanup(() => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = userName, AccessKeyId = keyId }));
        var creds = new BasicAWSCredentials(keyId, key.SecretAccessKey);
        // A new access key is eventually consistent: poll until STS accepts it.
        var probe = ctx.StsClient(credentials: creds);
        double? left = ctx.TimeLeftSeconds;
        var deadline = FidelityTime.Monotonic() + (left is null ? 60.0 : Math.Min(60.0, Math.Max(left!.Value - 30.0, 0.0)));

        while (true)
        {
            try
            {
                await probe.GetCallerIdentityAsync(new GetCallerIdentityRequest());
                return (creds, user.Arn);
            }
            catch (AmazonServiceException exc)
            {
                var code = exc.ErrorCode;

                if (FidelityTime.Monotonic() >= deadline)
                {
                    throw new FidelityAssertionException($"the new IAM user's access key never authenticated: {Py.Repr(code)}", exc);
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2.0));
        }
    }
}
