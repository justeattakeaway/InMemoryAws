// Translated from behavioral/sts/check_get_federation_token_name_special_chars_preserved_in_arn.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.get-federation-token-name-special-chars-preserved-in-arn</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetFederationTokenNameSpecialCharsPreservedInArn
{
    private const string Check = "get-federation-token-name-special-chars-preserved-in-arn";

    /// <summary>
    /// A GetFederationToken Name using the allowed special characters `+=,.@-` is preserved in
    /// FederatedUser.Arn and FederatedUserId, and GetCallerIdentity echoes the same ARN.
    /// </summary>
    [Test]
    [DisplayName("sts.get-federation-token-name-special-chars-preserved-in-arn")]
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
        var suffix = Py.Head(Guid.NewGuid().ToString("N"), 6);
        var name = $"sim2real+A=B,C.D@E-{suffix}";
        Ensure(2 <= name.Length && name.Length <= 32, $"test-constructed name {Py.Repr(name)} violates userNameType length bounds");

        var account = (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;
        var resp = await sts.GetFederationTokenAsync(new GetFederationTokenRequest { Name = name });
        var federatedUser = resp.FederatedUser;
        Ensure(
            federatedUser.Arn.EndsWith($"federated-user/{name}", StringComparison.Ordinal),
            $"expected Arn to end with 'federated-user/{name}', got {Py.Repr(federatedUser.Arn)}");
        Ensure(
            federatedUser.FederatedUserId == $"{account}:{name}",
            $"expected FederatedUserId {account}:{Py.Repr(name)}, got {Py.Repr(federatedUser.FederatedUserId)}");

        var identity = await ctx.StsClient(credentials: resp.Credentials).GetCallerIdentityAsync(new GetCallerIdentityRequest());
        Ensure(
            identity.Arn == federatedUser.Arn,
            $"expected GetCallerIdentity Arn to echo {Py.Repr(federatedUser.Arn)}, got {Py.Repr(identity.Arn)}");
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
