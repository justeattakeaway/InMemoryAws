// Translated from behavioral/sts/check_assume_role_credentials_expiration_anchored_to_requested_duration.py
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

/// <summary>sts.assume-role-credentials-expiration-anchored-to-requested-duration</summary>
[Category("AwsEvaluationSuite")]
public sealed class AssumeRoleCredentialsExpirationAnchoredToRequestedDuration
{
    // A field, not a literal: the SDK's analyzer refuses the literal.
    private static readonly int RefusedDurationSeconds = 500;

    private const string Check = "assume-role-credentials-expiration-anchored-to-requested-duration";

    /// <summary>
    /// AssumeRole credentials authenticate as the assumed role, Expiration is issue-time + the requested
    /// 900s, and DurationSeconds=500 (below the 900s floor) is refused ValidationError.
    /// </summary>
    [Test]
    [DisplayName("sts.assume-role-credentials-expiration-anchored-to-requested-duration")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var roleArn = await CreateAssumableRole(ctx);
        var sts = ctx.Sts;

        // Trust-policy propagation can still give a transient AccessDenied after the setup probe
        // succeeded; before/after bracket the attempt that succeeds so the TTL anchor stays precise.
        var (before, after, resp) = await AssumeRoleUntilPropagated(sts, roleArn, Py.Head(FidelityContext.UniqueName("behav-sess-"), 64));
        var creds = resp.Credentials;
        var assumedArn = resp.AssumedRoleUser.Arn;
        var roleClient = StsClientWithCreds(ctx, creds);

        // A brand-new session token can briefly lag propagation, so poll.
        var identity = await WaitForNewCredentials(roleClient);
        Ensure(identity.Arn == assumedArn, $"assumed-role credentials authenticated as {Py.Repr(identity.Arn)}, expected {Py.Repr(assumedArn)}");

        var expiration = At(creds.Expiration);
        Ensure(
            ((before.ToUnixTimeMilliseconds() / 1000.0) + 900) - 5 <= (expiration.ToUnixTimeMilliseconds() / 1000.0) && (expiration.ToUnixTimeMilliseconds() / 1000.0) <= (after.ToUnixTimeMilliseconds() / 1000.0) + 900 + 5,
            $"Expiration {Py.Repr(expiration)} is not requested-duration-900s from issuance window [{Py.Repr(before)}, {Py.Repr(after)}]");

        // botocore enforces DurationSeconds min=900 client-side, so validation is turned off to
        // let the service answer the below-floor request.
        var unvalidated = UnvalidatedStsClient(ctx);
        var (code, message) = await Refusal(() => unvalidated.AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = roleArn,
            RoleSessionName = Py.Head(FidelityContext.UniqueName("behav-sess-"), 64),
            DurationSeconds = RefusedDurationSeconds,
        }));
        Ensure(code == "ValidationError", $"unexpected code: {code}");
        Ensure(
            message == "1 validation error detected: Value '500' at 'durationSeconds' failed to satisfy constraint: Member must have value greater than or equal to 900",
            message);
    }

    private static async Task<string> CreateAssumableRole(FidelityContext ctx)
    {
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var callerArn = (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Arn;
        var roleName = Py.Head(FidelityContext.UniqueName("sim2real-behav-role-"), 64);
        JsonNode? trustPolicy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = callerArn },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = Dumps(trustPolicy),
            Tags = [new IamTag { Key = "sim2real-behav", Value = Check }],
        });
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }));
        var roleArn = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName })).Role.Arn;

        // IAM trust-policy propagation is eventually consistent; poll AssumeRole itself.
        var deadline = FidelityTime.Monotonic() + 30;
        string? lastCode = null;

        while (FidelityTime.Monotonic() < deadline)
        {
            try
            {
                await sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = "probe", DurationSeconds = 900 });
                return roleArn;
            }
            catch (AmazonServiceException exc)
            {
                lastCode = exc.ErrorCode;
                await FidelityTime.Delay(TimeSpan.FromSeconds(2));
            }
        }

        throw Fail($"role never became assumable within 30s (last_code={lastCode})");
    }

    /// <summary>
    /// Retry AssumeRole until trust-policy propagation catches up; return (before, after, response)
    /// bracketing the attempt that succeeded.
    /// </summary>
    private static async Task<(DateTimeOffset, DateTimeOffset, AssumeRoleResponse)> AssumeRoleUntilPropagated(AmazonSecurityTokenServiceClient stsClient, string roleArn, string sessionName, double timeoutS = 20.0, double intervalS = 2.0)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        string? lastCode = null;

        while (true)
        {
            var before = FidelityTime.UtcNow;

            AssumeRoleResponse resp = default!;
            try
            {
                resp = await stsClient.AssumeRoleAsync(new AssumeRoleRequest
                {
                    RoleArn = roleArn,
                    RoleSessionName = sessionName,
                    DurationSeconds = 900,
                });
            }
            catch (AmazonServiceException exc)
            {
                lastCode = exc.ErrorCode;

                if (FidelityTime.Monotonic() >= deadline)
                {
                    throw new FidelityAssertionException(
                        $"AssumeRole on a role whose trust policy already allows this caller never propagated within {timeoutS}s (last_code={lastCode})",
                        exc);
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
                continue;
            }

            var after = FidelityTime.UtcNow;
            return (before, after, resp);
        }
    }

    private static AmazonSecurityTokenServiceClient UnvalidatedStsClient(FidelityContext ctx)
    {
        // Client-side parameter validation off, so the SERVICE's own input validation answers
        // instead of a local ParamValidationError.
        return ctx.StsClient(maxAttempts: 1);
    }

    private static AmazonSecurityTokenServiceClient StsClientWithCreds(FidelityContext ctx, Credentials creds)
    {
        return ctx.StsClient(credentials: creds);
    }

    /// <summary>
    /// (code, message) of the error `fn` raises; AssertionError when it succeeds.
    /// </summary>
    private static Task<(string Code, string Message)> Refusal<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a refusal, but the call SUCCEEDED: {Py.Repr(result)}");

    /// <summary>
    /// Poll GetCallerIdentity until a brand-new session token stops failing InvalidClientTokenId.
    /// </summary>
    private static async Task<GetCallerIdentityResponse> WaitForNewCredentials(AmazonSecurityTokenServiceClient stsClient, double timeoutS = 30.0, double intervalS = 2.0)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        string? lastErr = null;

        while (FidelityTime.Monotonic() < deadline)
        {
            try
            {
                return await stsClient.GetCallerIdentityAsync(new GetCallerIdentityRequest());
            }
            catch (AmazonServiceException exc)
            {
                lastErr = exc.ErrorCode;
                await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            }
        }

        throw Fail($"new credentials never became valid within {timeoutS}s: {lastErr}");
    }
}
