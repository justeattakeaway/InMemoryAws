// Translated from behavioral/sts/check_e2e_federation_token_policy_restricts_then_expires.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.S3.Model;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.e2e-federation-token-policy-restricts-then-expires</summary>
[Category("AwsEvaluationSuite")]
public sealed class E2eFederationTokenPolicyRestrictsThenExpires
{
    // A field, not a literal: the SDK's analyzer refuses the literal.
    private static readonly int RefusedDurationSeconds = 899;

    private const string Check = "e2e-federation-token-policy-restricts-then-expires";

    /// <summary>
    /// A federation session scoped to s3:ListAllMyBuckets lists buckets and reports its Arn, but IAM
    /// rejects it with InvalidClientTokenId; Expiration is ~900 s out and DurationSeconds=899 fails
    /// ValidationError with the exact minimum-900 message.
    /// </summary>
    [Test]
    [DisplayName("sts.e2e-federation-token-policy-restricts-then-expires")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var userName = FidelityContext.UniqueName("sim2real-behav-feduser-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = userName, Tags = [new IamTag { Key = "sim2real", Value = Check }] });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName }));

        // Session permissions are the intersection of this policy and the
        // session Policy, so the S3 action must be granted here too.
        await iam.PutUserPolicyAsync(new PutUserPolicyRequest
        {
            UserName = userName,
            PolicyName = "allow-get-federation-token",
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(
                    new JsonObject { ["Effect"] = "Allow", ["Action"] = "sts:GetFederationToken", ["Resource"] = "*" },
                    new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:ListAllMyBuckets", ["Resource"] = "*" }),
            }),
        });
        ctx.OnCleanup(() => Ignore(
            () => iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = userName, PolicyName = "allow-get-federation-token" }),
            "NoSuchEntity"));

        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = userName })).AccessKey;
        var keyId = key.AccessKeyId;
        ctx.OnCleanup(() => Ignore(
            () => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = userName, AccessKeyId = keyId }),
            "NoSuchEntity"));
        var longTermCreds = new BasicAWSCredentials(keyId, key.SecretAccessKey);
        var longTermClient = ctx.StsClient(credentials: longTermCreds);
        await RetryUntilSuccess(() => longTermClient.GetCallerIdentityAsync(new GetCallerIdentityRequest()), timeoutS: 30.0, intervalS: 2.0);

        var fedName = Py.Head(FidelityContext.UniqueName("s2rfed-"), 32);
        JsonNode? scopedPolicy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:ListAllMyBuckets", ["Resource"] = "*" }),
        };

        async Task<GetFederationTokenResponse> GetFedToken()
        {
            return await longTermClient.GetFederationTokenAsync(new GetFederationTokenRequest
            {
                Name = fedName,
                Policy = Dumps(scopedPolicy),
                DurationSeconds = 900,
            });
        }

        // Session permissions are snapshotted at mint time, so a token minted before the identity
        // policy propagated never gains it; re-mint on each retry.
        GetFederationTokenResponse fedResult = null!;

        async Task<bool> MintAndProbe()
        {
            var minted = await GetFedToken();
            var s3Fed = ctx.S3Client(credentials: minted.Credentials);
            // raises if the intersection doesn't yet grant this
            await s3Fed.ListBucketsAsync(new ListBucketsRequest());
            fedResult = minted;
            return true;
        }

        await RetryUntilSuccess(MintAndProbe, timeoutS: 60.0, intervalS: 3.0);
        var creds = fedResult.Credentials;
        var fedArn = fedResult.FederatedUser.Arn;

        var stsFed = ctx.StsClient(credentials: creds);

        Ensure(
            (await stsFed.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Arn == fedArn,
            "sts_fed.get_caller_identity()['Arn'] == fed_arn");

        // A token from a regional STS endpoint fails IAM (us-east-1) with SignatureDoesNotMatch
        // before authorization, so a us-east-1-scoped token is minted for the IAM probe.
        var iamProbeCreds = await IamProbeCreds(ctx, longTermCreds, fedName, scopedPolicy?.DeepClone());
        var iamFed = ctx.IamClient(region: "us-east-1", credentials: iamProbeCreds);
        // The federated-user credential type is rejected at the authentication layer
        // (InvalidClientTokenId), not via policy evaluation.
        var (deniedCode, deniedMessage) = await ClientError(() => iamFed.ListUsersAsync(new ListUsersRequest()));
        Ensure(deniedCode == "InvalidClientTokenId", $"unexpected code: {deniedCode}");
        Ensure(deniedMessage == "The security token included in the request is invalid", deniedMessage);

        var expiration = At(creds.Expiration);
        var now = FidelityTime.UtcNow;
        var waitS = (expiration - now).TotalSeconds;
        Ensure(waitS > 0, "wait_s > 0");
        // The 900 s minimum duration exceeds the check's time budget, so expiry is not waited out;
        // the Expiration offset and the floor are asserted instead.
        Ensure(Math.Abs(waitS - 900) < 30, $"unexpected Expiration offset: {waitS}s");

        // The .NET SDK does not validate the minimum of 900 locally, so 899 reaches STS.
        var floorProbeClient = ctx.StsClient(credentials: longTermCreds);
        var (floorCode, floorMessage) = await ClientError(() => floorProbeClient.GetFederationTokenAsync(new GetFederationTokenRequest
        {
            Name = Py.Head(FidelityContext.UniqueName("s2rfedfloor-"), 32),
            Policy = Dumps(scopedPolicy),
            DurationSeconds = RefusedDurationSeconds,
        }));
        Ensure(floorCode == "ValidationError", $"unexpected code: {floorCode}");
        Ensure(
            floorMessage == "1 validation error detected: Value '899' at 'durationSeconds' failed to satisfy constraint: Member must have value greater than or equal to 900",
            floorMessage);
    }

    /// <summary>
    /// The (code, message) of the ClientError `fn` raises; an unexpected success fails loudly.
    /// </summary>
    private static Task<(string Code, string Message)> ClientError(Func<Task> fn) =>
        IamFidelity.Error(fn, "the call succeeded where AWS refuses it");

    private static async Task<Credentials> IamProbeCreds(FidelityContext ctx, AWSCredentials longTermCreds, string fedName, JsonNode? scopedPolicy)
    {
        var globalSts = ctx.StsClient(region: "us-east-1", credentials: longTermCreds);
        return (await globalSts.GetFederationTokenAsync(new GetFederationTokenRequest
        {
            Name = fedName,
            Policy = Dumps(scopedPolicy),
            DurationSeconds = 900,
        })).Credentials;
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
