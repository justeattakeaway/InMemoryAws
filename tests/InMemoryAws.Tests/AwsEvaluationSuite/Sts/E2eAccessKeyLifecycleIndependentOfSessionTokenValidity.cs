// Translated from behavioral/sts/check_e2e_access_key_lifecycle_independent_of_session_token_validity.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.e2e-access-key-lifecycle-independent-of-session-token-validity</summary>
[Category("AwsEvaluationSuite")]
public sealed class E2eAccessKeyLifecycleIndependentOfSessionTokenValidity
{
    private const string Check = "e2e-access-key-lifecycle-independent-of-session-token-validity";

    /// <summary>
    /// Deleting the IAM access key that minted a GetSessionToken session leaves the session credentials
    /// usable, and ListAccessKeys no longer lists the deleted key.
    /// </summary>
    [Test]
    [DisplayName("sts.e2e-access-key-lifecycle-independent-of-session-token-validity")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var userName = FidelityContext.UniqueName("sim2real-behav-akuser-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = userName, Tags = [new IamTag { Key = "sim2real-check", Value = Check }] });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName }));

        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = userName })).AccessKey;
        var keyId = key.AccessKeyId;
        var keyDeleted = new Dictionary<string, bool> { ["done"] = false };

        async Task CleanupKey()
        {
            if (!keyDeleted["done"])
            {
                await Ignore(() => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = userName, AccessKeyId = keyId }), "NoSuchEntity");
            }
        }

        ctx.OnCleanup(CleanupKey);

        JsonNode? longTermCreds = new JsonObject { ["AccessKeyId"] = keyId, ["SecretAccessKey"] = key.SecretAccessKey };

        // New IAM access keys are eventually consistent; poll until usable.
        var longTermClient = ctx.StsClient(credentials: SigningCredentials(longTermCreds!));
        await RetryUntilSuccess(() => longTermClient.GetCallerIdentityAsync(new GetCallerIdentityRequest()), timeoutS: 30.0, intervalS: 2.0);

        var sessionCreds = (await longTermClient.GetSessionTokenAsync(new GetSessionTokenRequest { DurationSeconds = 900 })).Credentials;
        var sessionClient = ctx.StsClient(credentials: sessionCreds);

        await iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = userName, AccessKeyId = keyId });
        keyDeleted["done"] = true;

        var identity = await sessionClient.GetCallerIdentityAsync(new GetCallerIdentityRequest());
        Ensure(
            identity.Arn.EndsWith($":user/{userName}", StringComparison.Ordinal),
            $"expected session-token credentials minted before key deletion to still resolve to user/{userName}, got {Py.Repr(identity.Arn)}");

        // Deletion is checked via ListAccessKeys: signature validation with a just-deleted key can
        // keep succeeding for over 240s, longer than the check's time budget allows polling for.
        var remainingKeyIds = ((await iam.ListAccessKeysAsync(new ListAccessKeysRequest { UserName = userName })).AccessKeyMetadata ?? []).Select(k => k.AccessKeyId).ToList();
        Ensure(
            !remainingKeyIds.Contains(keyId),
            $"expected deleted key {Py.Repr(keyId)} absent from ListAccessKeys, still present in {Py.Repr(remainingKeyIds)}");
    }

    private static async Task<T> RetryUntilSuccess<T>(Func<Task<T>> fn, double timeoutS, double intervalS)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        AmazonServiceException? lastExc = null;

        while (FidelityTime.Monotonic() < deadline)
        {
            try
            {
                return await fn();
            }
            catch (AmazonServiceException exc)
            {
                lastExc = exc;
                await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            }
        }

        throw Fail($"operation never succeeded within {timeoutS}s: {lastExc?.Message}");
    }
}
