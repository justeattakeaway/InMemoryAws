// Translated from behavioral/sts/check_session_token_credentials_expiration_anchored_to_requested_duration.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.session-token-credentials-expiration-anchored-to-requested-duration</summary>
[Category("AwsEvaluationSuite")]
public sealed class SessionTokenCredentialsExpirationAnchoredToRequestedDuration
{
    // A field, not a literal: the SDK's analyzer refuses the literal.
    private static readonly int RefusedDurationSeconds = 500;

    private const string Check = "session-token-credentials-expiration-anchored-to-requested-duration";

    /// <summary>
    /// GetSessionToken credentials authenticate immediately, their Expiration is issue time plus the
    /// requested DurationSeconds, and a duration below the 900s minimum is a ValidationError.
    /// </summary>
    [Test]
    [DisplayName("sts.session-token-credentials-expiration-anchored-to-requested-duration")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var (userCreds, _) = await IamUserCreds(ctx);
        var sts = ctx.StsClient(credentials: userCreds);
        var unvalidatedSts = ctx.StsClient(credentials: userCreds);
        var baseIdentity = await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest());

        var before = FidelityTime.UtcNow;
        var resp = await sts.GetSessionTokenAsync(new GetSessionTokenRequest { DurationSeconds = 900 });
        var after = FidelityTime.UtcNow;
        var creds = resp.Credentials;
        var sessionClient = ctx.StsClient(credentials: creds);

        // Positive control: freshly-issued credentials authenticate immediately and
        // resolve to the SAME identity as the long-term caller (GetSessionToken does
        // not change identity, only issues temporary keys for it).
        var identity = await sessionClient.GetCallerIdentityAsync(new GetCallerIdentityRequest());
        Ensure(identity.Account == baseIdentity.Account, "identity['Account'] == base_identity['Account']");
        Ensure(identity.Arn == baseIdentity.Arn, "identity['Arn'] == base_identity['Arn']");

        // The TTL contract: Expiration must land within [before, after] + 900s, i.e. the
        // server anchors the window to its OWN issue time plus exactly the requested
        // duration -- not some other value.
        var expiration = At(creds.Expiration);
        Ensure(
            ((before.ToUnixTimeMilliseconds() / 1000.0) + 900) - 5 <= (expiration.ToUnixTimeMilliseconds() / 1000.0) && (expiration.ToUnixTimeMilliseconds() / 1000.0) <= (after.ToUnixTimeMilliseconds() / 1000.0) + 900 + 5,
            $"Expiration {Py.Repr(expiration)} is not requested-duration-900s from issuance window [{Py.Repr(before)}, {Py.Repr(after)}]");

        // A duration below the 900s floor must be rejected by the service, not clamped. Client-side
        // parameter validation is disabled so the request reaches the service instead of botocore.
        var error = await Error(() => unvalidatedSts.GetSessionTokenAsync(new GetSessionTokenRequest { DurationSeconds = RefusedDurationSeconds }));
        Ensure(error.ErrorCode == "ValidationError", $"unexpected code: {Py.Repr(error.ErrorCode)}");
        var expectedMessage = "1 validation error detected: Value '500' at 'durationSeconds' failed to satisfy constraint: Member must have value greater than or equal to 900";
        Ensure(error.Message == expectedMessage, $"unexpected message: expected {Py.Repr(expectedMessage)}, got {Py.Repr(error.Message)}");
    }

    /// <summary>
    /// Call fn() and return the botocore Error (Code and Message) it raises; an unexpected success raises
    /// rather than surfacing as an error-code mismatch.
    /// </summary>
    private static async Task<AmazonServiceException> Error<T>(Func<Task<T>> fn)
    {
        T result = default!;
        try
        {
            result = await fn();
        }
        catch (AmazonServiceException exc)
        {
            return exc;
        }

        throw Fail($"expected rejection, but the call SUCCEEDED and returned {Py.Repr(result)}");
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
