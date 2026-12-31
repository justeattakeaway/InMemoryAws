// Translated from behavioral/sts/check_federation_token_credentials_expiration_anchored_to_requested_duration.py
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

/// <summary>sts.federation-token-credentials-expiration-anchored-to-requested-duration</summary>
[Category("AwsEvaluationSuite")]
public sealed class FederationTokenCredentialsExpirationAnchoredToRequestedDuration
{
    // A field, not a literal: the SDK's analyzer refuses the literal.
    private static readonly int RefusedDurationSeconds = 500;

    private const string Check = "federation-token-credentials-expiration-anchored-to-requested-duration";

    /// <summary>
    /// GetFederationToken credentials authenticate as the federated user immediately, Expiration is
    /// issue-time + 900 s, and DurationSeconds=500 fails ValidationError with the exact message.
    /// </summary>
    [Test]
    [DisplayName("sts.federation-token-credentials-expiration-anchored-to-requested-duration")]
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
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "sts:GetCallerIdentity", ["Resource"] = "*" }),
        };
        var before = FidelityTime.UtcNow;
        var resp = await sts.GetFederationTokenAsync(new GetFederationTokenRequest
        {
            Name = Py.Head(FidelityContext.UniqueName("fed-user-"), 32),
            Policy = Dumps(policy),
            DurationSeconds = 900,
        });
        var after = FidelityTime.UtcNow;
        var creds = resp.Credentials;
        var federatedArn = resp.FederatedUser.Arn;
        var fedClient = StsClientWithCreds(ctx, creds);

        var identity = await fedClient.GetCallerIdentityAsync(new GetCallerIdentityRequest());
        Ensure(identity.Arn == federatedArn, $"federated credentials authenticated as {Py.Repr(identity.Arn)}, expected {Py.Repr(federatedArn)}");

        var expiration = At(creds.Expiration);
        Ensure(
            ((before.ToUnixTimeMilliseconds() / 1000.0) + 900) - 5 <= (expiration.ToUnixTimeMilliseconds() / 1000.0) && (expiration.ToUnixTimeMilliseconds() / 1000.0) <= (after.ToUnixTimeMilliseconds() / 1000.0) + 900 + 5,
            $"Expiration {Py.Repr(expiration)} is not requested-duration-900s from issuance window [{Py.Repr(before)}, {Py.Repr(after)}]");

        // botocore validates min=900 locally; disable client-side validation so 500 reaches STS.
        var stsUnvalidated = ctx.StsClient(credentials: userCreds);
        var (code, message) = await ClientError(() => stsUnvalidated.GetFederationTokenAsync(new GetFederationTokenRequest
        {
            Name = Py.Head(FidelityContext.UniqueName("fed-user-"), 32),
            Policy = Dumps(policy),
            DurationSeconds = RefusedDurationSeconds,
        }));
        Ensure(code == "ValidationError", $"unexpected code: {code}");
        Ensure(
            message == "1 validation error detected: Value '500' at 'durationSeconds' failed to satisfy constraint: Member must have value greater than or equal to 900",
            message);
    }

    private static AmazonSecurityTokenServiceClient StsClientWithCreds(FidelityContext ctx, Credentials creds)
    {
        return ctx.StsClient(credentials: creds);
    }

    /// <summary>
    /// The (code, message) of the ClientError `fn` raises; an unexpected success fails loudly.
    /// </summary>
    private static Task<(string Code, string Message)> ClientError(Func<Task> fn) =>
        IamFidelity.Error(fn, "call unexpectedly succeeded");

    /// <summary>
    /// A fresh IAM user's long-term access key (`creds` for ctx.client) and the user's ARN.
    /// GetFederationToken requires an IAM user's long-term credentials.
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
