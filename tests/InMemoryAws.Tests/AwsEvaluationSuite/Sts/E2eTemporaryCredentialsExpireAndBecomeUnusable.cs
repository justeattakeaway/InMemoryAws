// Translated from behavioral/sts/check_e2e_temporary_credentials_expire_and_become_unusable.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.e2e-temporary-credentials-expire-and-become-unusable</summary>
[Category("AwsEvaluationSuite")]
public sealed class E2eTemporaryCredentialsExpireAndBecomeUnusable
{
    // A field, not a literal: the SDK's analyzer refuses the literal.
    private static readonly int RefusedDurationSeconds = 899;

    private const string Check = "e2e-temporary-credentials-expire-and-become-unusable";

    /// <summary>
    /// AssumeRole credentials work immediately, Expiration matches DurationSeconds=900, and
    /// DurationSeconds=899 fails ValidationError with the exact minimum-900 message. Reference:
    /// https://docs.aws.amazon.com/STS/latest/APIReference/API_AssumeRole.html
    /// </summary>
    [Test]
    [DisplayName("sts.e2e-temporary-credentials-expire-and-become-unusable")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var accountId = (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;

        var roleName = FidelityContext.UniqueName("sim2real-behav-expirerole-");
        JsonNode? trustPolicy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{accountId}:root" },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        var roleArn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = Dumps(trustPolicy),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role.Arn;
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }));

        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = roleName,
            PolicyName = "allow-caller-identity",
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "sts:GetCallerIdentity", ["Resource"] = "*" }),
            }),
        });
        ctx.OnCleanup(() => Ignore(
            () => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = roleName, PolicyName = "allow-caller-identity" }),
            "NoSuchEntity"));

        async Task<Credentials> Assume()
        {
            return (await sts.AssumeRoleAsync(new AssumeRoleRequest
            {
                RoleArn = roleArn,
                RoleSessionName = "expiring-session",
                DurationSeconds = 900,
            })).Credentials;
        }

        var creds = await RetryUntilSuccess(Assume, timeoutS: 90.0, intervalS: 3.0);
        var client = ctx.StsClient(credentials: creds);

        var identity = await client.GetCallerIdentityAsync(new GetCallerIdentityRequest());
        Ensure(identity.Arn.Contains($":assumed-role/{roleName}/", StringComparison.Ordinal), "f':assumed-role/{role_name}/' in identity['Arn']");

        var expiration = At(creds.Expiration);
        var now = FidelityTime.UtcNow;
        var waitS = (expiration - now).TotalSeconds;
        Ensure(waitS > 0, "wait_s > 0");
        // The 900 s minimum duration exceeds the check's time budget, so expiry is not waited out.
        Ensure(Math.Abs(waitS - 900) < 30, $"unexpected Expiration offset: {waitS}s");

        var floorProbeSts = ctx.Sts;
        var (floorCode, floorMessage) = await ClientError(() => floorProbeSts.AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = roleArn,
            RoleSessionName = "too-short-session",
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
