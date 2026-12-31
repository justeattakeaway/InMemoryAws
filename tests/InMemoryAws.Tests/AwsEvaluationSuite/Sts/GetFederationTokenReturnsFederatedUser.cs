// Translated from behavioral/sts/check_get_federation_token_returns_federated_user.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.get-federation-token-returns-federated-user</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetFederationTokenReturnsFederatedUser
{
    private const string Check = "get-federation-token-returns-federated-user";

    /// <summary>
    /// GetFederationToken returns a FederatedUser whose Arn and Id embed Name, and GetCallerIdentity
    /// through the minted credentials reports that same Arn and UserId.
    /// </summary>
    [Test]
    [DisplayName("sts.get-federation-token-returns-federated-user")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);

        var (userCreds, _) = await IamUserCreds(
            ctx,
            new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "sts:GetFederationToken", ["Resource"] = "*" }),
            });
        var sts = ctx.StsClient(credentials: userCreds);

        var name = FidelityContext.UniqueName("sim2real-behav-fed-");
        JsonNode? policy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:ListAllMyBuckets", ["Resource"] = "*" }),
        };

        async Task<object?> Mint()
        {
            try
            {
                return await sts.GetFederationTokenAsync(new GetFederationTokenRequest
                {
                    Name = name,
                    Policy = Dumps(policy),
                    DurationSeconds = 3600,
                });
            }
            catch (AmazonServiceException exc)
            {
                // The user's just-attached policy is eventually consistent: retry until the deadline.
                return exc.Message;
            }
        }

        double? left = ctx.TimeLeftSeconds;
        var resp = await PollUntil(
            Mint,
            r => r is GetFederationTokenResponse,
            left is null ? 60.0 : Math.Min(60.0, Math.Max(left!.Value - 30.0, 0.0)),
            intervalS: 2.0,
            description: "the IAM user's sts:GetFederationToken permission took effect");
        var fed = ((GetFederationTokenResponse)resp!).FederatedUser;
        Ensure(
            fed.Arn.EndsWith($"federated-user/{name}", StringComparison.Ordinal),
            $"FederatedUser.Arn must embed the requested Name {Py.Repr(name)}; got {Py.Repr(fed.Arn)}");
        Ensure(
            fed.FederatedUserId.EndsWith($":{name}", StringComparison.Ordinal),
            $"FederatedUser.FederatedUserId must embed the requested Name {Py.Repr(name)}; got {Py.Repr(fed.FederatedUserId)}");
        var creds = ((GetFederationTokenResponse)resp!).Credentials;
        Ensure(!string.IsNullOrEmpty(creds.SessionToken), "GetFederationToken must return a non-empty SessionToken");

        var probe = ctx.StsClient(credentials: creds);

        async Task<object?> TryIdentity()
        {
            try
            {
                return await probe.GetCallerIdentityAsync(new GetCallerIdentityRequest());
            }
            catch (AmazonServiceException exc)
            {
                return exc.ErrorCode;
            }
        }

        var identity = await PollUntil(
            TryIdentity,
            r => r is GetCallerIdentityResponse,
            timeoutS: 60.0,
            intervalS: 2.0,
            description: "minted federation-token credentials became usable via GetCallerIdentity");
        Ensure(
            ((GetCallerIdentityResponse)identity!).Arn == fed.Arn,
            $"GetCallerIdentity through the minted credentials must report the SAME Arn GetFederationToken promised; expected {Py.Repr(fed.Arn)}, got {Py.Repr(((GetCallerIdentityResponse)identity!).Arn)}");
        Ensure(
            ((GetCallerIdentityResponse)identity!).UserId == fed.FederatedUserId,
            $"GetCallerIdentity's UserId must equal the FederatedUserId GetFederationToken promised; expected {Py.Repr(fed.FederatedUserId)}, got {Py.Repr(((GetCallerIdentityResponse)identity!).UserId)}");
    }

    /// <summary>
    /// Bounded poll to a condition; raises on deadline miss.
    /// </summary>
    private static async Task<T> PollUntil<T, T2>(Func<Task<T>> probe, Func<T, bool> predicate, double timeoutS, double intervalS, T2 description)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;

        while (true)
        {
            var last = await probe();

            if (predicate(last))
            {
                return last;
            }

            if (FidelityTime.Monotonic() >= deadline)
            {
                throw Fail($"{Py.Str(description)} not reached within {timeoutS}s; last observed: {Py.Repr(last)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
        }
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
