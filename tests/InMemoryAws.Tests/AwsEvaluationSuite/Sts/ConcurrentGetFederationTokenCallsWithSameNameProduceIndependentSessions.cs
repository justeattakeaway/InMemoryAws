// Translated from behavioral/sts/check_concurrent_get_federation_token_calls_with_same_name_produce_independent_sessions.py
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

/// <summary>sts.concurrent-get-federation-token-calls-with-same-name-produce-independent-sessions</summary>
[Category("AwsEvaluationSuite")]
public sealed class ConcurrentGetFederationTokenCallsWithSameNameProduceIndependentSessions
{
    private const string Check = "concurrent-get-federation-token-calls-with-same-name-produce-independent-sessions";

    /// <summary>
    /// Two simultaneous GetFederationToken calls that pass the identical federated-user Name mint
    /// independent, non-colliding credential sets (distinct access key / secret / session token) that both
    /// resolve to the same federated identity and are each independently usable.
    /// </summary>
    [Test]
    [DisplayName("sts.concurrent-get-federation-token-calls-with-same-name-produce-independent-sessions")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;

        var userName = FidelityContext.UniqueName("sim2real-behav-fedtok-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = userName, Tags = [new IamTag { Key = "sim2real", Value = Check }] });

        async Task DeleteUser()
        {
            foreach (var key in ((await iam.ListAccessKeysAsync(new ListAccessKeysRequest { UserName = userName })).AccessKeyMetadata ?? []))
            {
                await iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = userName, AccessKeyId = key.AccessKeyId });
            }

            foreach (var pol in ((await iam.ListAttachedUserPoliciesAsync(new ListAttachedUserPoliciesRequest { UserName = userName })).AttachedPolicies ?? []))
            {
                await iam.DetachUserPolicyAsync(new DetachUserPolicyRequest { UserName = userName, PolicyArn = pol.PolicyArn });
            }

            await iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName });
        }

        ctx.OnCleanup(DeleteUser);

        // GetFederationToken must be called with long-term IAM *user* credentials (not a role
        // session, not root) -- provision a real user + key. Admin so the session policy below,
        // intersected with the user's identity policy, resolves to exactly what we pass.
        await iam.AttachUserPolicyAsync(new AttachUserPolicyRequest
        {
            UserName = userName,
            PolicyArn = "arn:aws:iam::aws:policy/AdministratorAccess",
        });
        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = userName })).AccessKey;

        var fedClient = ctx.StsClient(credentials: new BasicAWSCredentials(key.AccessKeyId, key.SecretAccessKey));

        var deadline = FidelityTime.Monotonic() + 30;
        var ready = false;

        while (FidelityTime.Monotonic() < deadline)
        {
            try
            {
                await fedClient.GetCallerIdentityAsync(new GetCallerIdentityRequest());
                ready = true;
                break;
            }
            catch (AmazonServiceException)
            {
                await FidelityTime.Delay(TimeSpan.FromSeconds(1));
            }
        }

        Ensure(ready, "new IAM user access key never became usable");

        var federatedName = Py.Head(FidelityContext.UniqueName("fed-"), 32);
        var sessionPolicy = Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "sts:GetCallerIdentity", ["Resource"] = "*" }),
        });

        async Task<GetFederationTokenResponse> GetToken()
        {
            return await fedClient.GetFederationTokenAsync(new GetFederationTokenRequest
            {
                Name = federatedName,
                Policy = sessionPolicy,
                DurationSeconds = 900,
            });
        }

        GetFederationTokenResponse respA;
        GetFederationTokenResponse respB;
        using (ctx.Concurrently())
        {
            var futA = FidelityTime.Run(GetToken);
            var futB = FidelityTime.Run(GetToken);
            respA = await futA;
            respB = await futB;
        }

        var credsA = respA.Credentials;
        var credsB = respB.Credentials;
        Ensure(
            credsA.AccessKeyId != credsB.AccessKeyId,
            $"concurrent GetFederationToken calls collided on AccessKeyId: both={Py.Repr(credsA.AccessKeyId)}");
        Ensure(
            credsA.SecretAccessKey != credsB.SecretAccessKey,
            "concurrent GetFederationToken calls collided on SecretAccessKey");
        Ensure(
            credsA.SessionToken != credsB.SessionToken,
            "concurrent GetFederationToken calls collided on SessionToken");

        var userA = respA.FederatedUser;
        var userB = respB.FederatedUser;
        Ensure(
            userA.Arn == userB.Arn,
            $"same federated Name should yield the same FederatedUser.Arn: {Py.Repr(userA.Arn)} != {Py.Repr(userB.Arn)}");
        Ensure(
            userA.FederatedUserId == userB.FederatedUserId,
            $"same federated Name should yield the same FederatedUserId: {Py.Repr(userA.FederatedUserId)} != {Py.Repr(userB.FederatedUserId)}");
        Ensure(
            userA.Arn.Contains(federatedName, StringComparison.Ordinal),
            $"expected federated Name {Py.Repr(federatedName)} in FederatedUser.Arn, got {Py.Repr(userA.Arn)}");

        var clientA = ClientFromCreds(ctx, credsA);
        var clientB = ClientFromCreds(ctx, credsB);
        var identityA = await clientA.GetCallerIdentityAsync(new GetCallerIdentityRequest());
        var identityB = await clientB.GetCallerIdentityAsync(new GetCallerIdentityRequest());

        // Both independently-issued credential sets resolve to the same federated identity...
        Ensure(
            identityA.Arn == userA.Arn && userA.Arn == identityB.Arn,
            $"both credential sets should resolve to FederatedUser.Arn {Py.Repr(userA.Arn)} via an independent GetCallerIdentity, got {Py.Repr(identityA.Arn)} and {Py.Repr(identityB.Arn)}");
        Ensure(
            identityA.UserId == identityB.UserId && identityB.UserId == userA.FederatedUserId,
            $"both credential sets should resolve to FederatedUserId {Py.Repr(userA.FederatedUserId)} via an independent GetCallerIdentity, got {Py.Repr(identityA.UserId)} and {Py.Repr(identityB.UserId)}");
    }

    private static AmazonSecurityTokenServiceClient ClientFromCreds(FidelityContext ctx, Credentials creds)
    {
        return ctx.StsClient(credentials: new SessionAWSCredentials(creds.AccessKeyId, creds.SecretAccessKey, creds.SessionToken));
    }
}
