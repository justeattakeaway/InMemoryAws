// Translated from behavioral/sts/check_get_session_token_cannot_call_other_sts_operations.py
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

/// <summary>sts.get-session-token-cannot-call-other-sts-operations</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetSessionTokenCannotCallOtherStsOperations
{
    private const string Check = "get-session-token-cannot-call-other-sts-operations";

    /// <summary>
    /// GetSessionToken creds may NOT call other STS APIs even with an allow-all user policy. Real STS
    /// refuses to serve any STS API other than AssumeRole/GetCallerIdentity to a GetSessionToken-derived
    /// session, regardless of IAM policy.
    /// </summary>
    [Test]
    [DisplayName("sts.get-session-token-cannot-call-other-sts-operations")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);

        var (userCreds, _) = await IamUserCreds(
            ctx,
            new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "sts:*", ["Resource"] = "*" }),
            });
        var sts = ctx.StsClient(credentials: userCreds);

        // The (code, message) of a refused call. Raises when the call SUCCEEDS, so an over-permissive target is reported
        // as such rather than as a code mismatch.
        static Task<(string Code, string Message)> Refusal<T>(Func<Task<T>> fn) =>
            IamFidelity.Error(fn, result => $"expected the call to be refused, but it SUCCEEDED: {Py.Repr(result)}");

        async Task<T> PollUntil<T>(Func<Task<T>> probe, Func<T, bool> predicate, int timeoutS = 60, double intervalS = 1.0, string description = "condition")
        {
            var deadline = FidelityTime.Monotonic() + timeoutS;
            T last = default!;

            while (FidelityTime.Monotonic() < deadline)
            {
                last = await probe();

                if (predicate(last))
                {
                    return last;
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            }

            throw Fail($"{description} not met within {timeoutS}s. Last result: {Py.Repr(last)}");
        }

        async Task<GetCallerIdentityResponse?> TryCallerIdentity(AmazonSecurityTokenServiceClient client)
        {
            try
            {
                return await client.GetCallerIdentityAsync(new GetCallerIdentityRequest());
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode == "InvalidClientTokenId")
                {
                    return null;
                }

                throw;
            }
        }

        var sessionResp = await sts.GetSessionTokenAsync(new GetSessionTokenRequest());
        var creds = sessionResp.Credentials;
        var sessionClient = ctx.StsClient(credentials: creds);

        // Positive control: the session-token creds must work for at least one STS API
        // (GetCallerIdentity), so the AccessDenied below is the GetFederationToken-specific
        // restriction and not evidence of creds that are broadly broken or denied. Freshly
        // issued temporary credentials are eventually consistent, so poll to the first success.
        var identity = await PollUntil(
            () => TryCallerIdentity(sessionClient),
            r => r is not null,
            timeoutS: 60,
            intervalS: 2.0,
            description: "temporary credentials became active");
        Ensure(
            !string.IsNullOrEmpty(identity?.Arn),
            $"GetSessionToken credentials must be able to call GetCallerIdentity (positive control), got response={Py.Repr(identity)}");

        var (code, message) = await PollUntil(
            () => Refusal(() => sessionClient.GetFederationTokenAsync(new GetFederationTokenRequest { Name = "sim2realbehavprobe" })),
            r => r.Code != "InvalidClientTokenId",
            timeoutS: 30,
            intervalS: 3.0,
            description: "refusal past credential propagation");
        Ensure(
            code == "AccessDenied",
            $"GetSessionToken credentials must not be able to call GetFederationToken even with an allow-all identity policy, got code={Py.Repr(code)}");
        var expectedMessage = "Cannot call GetFederationToken with session credentials";
        Ensure(message == expectedMessage, $"expected the refusal message {Py.Repr(expectedMessage)}, got {Py.Repr(message)}");
    }

    /// <summary>
    /// A fresh IAM user's long-term access key (`creds` for ctx.client) and the user's ARN. GetSessionToken
    /// and GetFederationToken take an IAM user's long-term credentials, so the check signs them with a user
    /// of its own instead of the runner's identity.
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
