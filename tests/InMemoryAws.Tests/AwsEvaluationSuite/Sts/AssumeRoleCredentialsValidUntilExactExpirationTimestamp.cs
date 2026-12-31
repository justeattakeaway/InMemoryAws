// Translated from behavioral/sts/check_assume_role_credentials_valid_until_exact_expiration_timestamp.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.assume-role-credentials-valid-until-exact-expiration-timestamp</summary>
[Category("AwsEvaluationSuite")]
public sealed class AssumeRoleCredentialsValidUntilExactExpirationTimestamp
{
    // A field, not a literal: the SDK's analyzer refuses the literal.
    private static readonly int RefusedDurationSeconds = 899;

    private const string Check = "assume-role-credentials-valid-until-exact-expiration-timestamp";

    /// <summary>
    /// AssumeRole credentials work immediately, Expiration is issue time + DurationSeconds, and the service
    /// itself rejects a DurationSeconds below the 900s floor rather than clamping it. Reference:
    /// https://docs.aws.amazon.com/STS/latest/APIReference/API_AssumeRole.html
    /// </summary>
    [Test]
    [DisplayName("sts.assume-role-credentials-valid-until-exact-expiration-timestamp")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var accountId = (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;
        var roleName = FidelityContext.UniqueName("sim2real-behav-role-");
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
            PolicyName = "perm",
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "sts:GetCallerIdentity", ["Resource"] = "*" }),
            }),
        });
        ctx.OnCleanup(() => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = roleName, PolicyName = "perm" }));
        await WarmUpAssumeRole(ctx, roleArn);

        var before = FidelityTime.UtcNow;
        var resp = await sts.AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = roleArn,
            RoleSessionName = FidelityContext.UniqueName("sess-ttl-"),
            DurationSeconds = 900,
        });
        var after = FidelityTime.UtcNow;
        var creds = resp.Credentials;
        var expiration = At(creds.Expiration);
        var sessionSts = ctx.StsClient(credentials: creds);

        var identity = await sessionSts.GetCallerIdentityAsync(new GetCallerIdentityRequest());
        Ensure(
            identity.Arn == resp.AssumedRoleUser.Arn,
            $"expected assumed-role ARN {Py.Repr(resp.AssumedRoleUser.Arn)}, got {Py.Repr(identity.Arn)}");

        // Waiting out the 900s minimum window does not fit the check's time budget, so the window
        // bound is checked via the exact Expiration value plus enforcement of the floor below.
        Ensure(
            ((before.ToUnixTimeMilliseconds() / 1000.0) + 900) - 5 <= (expiration.ToUnixTimeMilliseconds() / 1000.0) && (expiration.ToUnixTimeMilliseconds() / 1000.0) <= (after.ToUnixTimeMilliseconds() / 1000.0) + 900 + 5,
            $"Expiration {Py.Repr(expiration)} is not requested-duration-900s from the issuance window [{Py.Repr(before)}, {Py.Repr(after)}]");

        // Parameter validation is off so DurationSeconds=899 reaches the service; botocore's own
        // shape range would otherwise reject it locally against any target.
        var unvalidatedSts = ctx.Sts;
        var (floorCode, floorMessage) = await Refusal(() => unvalidatedSts.AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = roleArn,
            RoleSessionName = "too-short-session",
            DurationSeconds = RefusedDurationSeconds,
        }));
        Ensure(floorCode == "ValidationError", $"expected the floor to be enforced with ValidationError, got {Py.Repr(floorCode)}");
        Ensure(
            floorMessage == "1 validation error detected: Value '899' at 'durationSeconds' failed to satisfy constraint: Member must have value greater than or equal to 900",
            floorMessage);
    }

    private static async Task<Credentials> WarmUpAssumeRole(FidelityContext ctx, string roleArn, double timeoutS = 45.0, double intervalS = 3.0)
    {
        var sts = ctx.Sts;
        var deadline = FidelityTime.Monotonic() + timeoutS;
        AmazonServiceException? lastExc = null;

        while (FidelityTime.Monotonic() < deadline)
        {
            try
            {
                return (await sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = "warmup" })).Credentials;
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "AccessDenied")
                {
                    throw;
                }

                lastExc = exc;
                await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            }
        }

        throw Fail($"role never became assumable within {timeoutS}s: {lastExc?.Message}");
    }

    /// <summary>
    /// (code, message) of the error `fn` raises; AssertionError when it succeeds.
    /// </summary>
    private static Task<(string Code, string Message)> Refusal<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a refusal, but the call SUCCEEDED: {Py.Repr(result)}");
}
