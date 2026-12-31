// Translated from behavioral/sts/check_get_session_token_duration_below_minimum_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.get-session-token-duration-below-minimum-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetSessionTokenDurationBelowMinimumRejected
{
    // A field, not a literal: the SDK's analyzer refuses the literal.
    private static readonly int RefusedDurationSeconds = 100;

    private const string Check = "get-session-token-duration-below-minimum-rejected";

    /// <summary>
    /// DurationSeconds below the 900s minimum must be rejected on GetSessionToken.
    /// </summary>
    [Test]
    [DisplayName("sts.get-session-token-duration-below-minimum-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);

        static Task<(string Code, string Message)> Refusal<T>(Func<Task<T>> fn) =>
            IamFidelity.Error(fn, result => $"expected DurationSeconds < 900 to be rejected, but it SUCCEEDED and returned {Py.Repr(result)}");

        var (userCreds, _) = await IamUserCreds(ctx);
        var client = ctx.StsClient(credentials: userCreds, maxAttempts: 1);

        // Positive control: the documented floor itself (900s) must be ACCEPTED, so this check
        // cannot pass merely because the target refuses every GetSessionToken call.
        var accepted = await client.GetSessionTokenAsync(new GetSessionTokenRequest { DurationSeconds = 900 });
        var creds = accepted.Credentials;
        Ensure(
            !string.IsNullOrEmpty(creds.SessionToken) && !string.IsNullOrEmpty(creds.AccessKeyId),
            $"expected DurationSeconds=900 (the documented minimum) to succeed, got {Py.Repr(accepted)}");

        var (code, message) = await Refusal(() => client.GetSessionTokenAsync(new GetSessionTokenRequest { DurationSeconds = RefusedDurationSeconds }));
        Ensure(code == "ValidationError", $"expected ValidationError for DurationSeconds < 900, got {code}");
        var expectedMessage = "1 validation error detected: Value '100' at 'durationSeconds' failed to satisfy constraint: Member must have value greater than or equal to 900";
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
