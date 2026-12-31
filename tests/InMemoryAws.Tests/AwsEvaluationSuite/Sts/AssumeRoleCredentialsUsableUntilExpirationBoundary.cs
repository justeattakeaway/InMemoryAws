// Translated from behavioral/sts/check_assume_role_credentials_usable_until_expiration_boundary.py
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

/// <summary>sts.assume-role-credentials-usable-until-expiration-boundary</summary>
[Category("AwsEvaluationSuite")]
public sealed class AssumeRoleCredentialsUsableUntilExpirationBoundary
{
    // A field, not a literal: the SDK's analyzer refuses the literal.
    private static readonly int RefusedDurationSeconds = 999_999;

    private const string Check = "assume-role-credentials-usable-until-expiration-boundary";

    /// <summary>
    /// AssumeRole credentials keep authenticating across a 10s window, a second AssumeRole gets its own
    /// later Expiration, and a DurationSeconds above the 43200s ceiling is rejected by the service rather
    /// than clamped.
    /// </summary>
    [Test]
    [DisplayName("sts.assume-role-credentials-usable-until-expiration-boundary")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var roleArn = await CreateAssumableRole(ctx);
        var sts = ctx.Sts;
        var resp = await AssumeRoleToleratingPropagationLag(
            sts,
            new AssumeRoleRequest
            {
                RoleArn = roleArn,
                RoleSessionName = Py.Head(FidelityContext.UniqueName("behav-sess-"), 64),
                DurationSeconds = 900,
            });
        var issuedAt = FidelityTime.Monotonic();
        var creds = resp.Credentials;
        var assumedArn = resp.AssumedRoleUser.Arn;
        var expiration = At(creds.Expiration);
        var roleClient = StsClientWithCreds(ctx, creds);

        var identityEarly = await roleClient.GetCallerIdentityAsync(new GetCallerIdentityRequest());
        Ensure(
            identityEarly.Arn == assumedArn,
            $"assumed-role credentials authenticated as {Py.Repr(identityEarly.Arn)}, expected {Py.Repr(assumedArn)}");

        // Waiting out the 900s minimum window does not fit the check's time budget, so this
        // polls a bounded window instead: the same credentials must authenticate at every poll.
        var windowEnd = issuedAt + 10;

        while (true)
        {
            var identityMid = await roleClient.GetCallerIdentityAsync(new GetCallerIdentityRequest());
            Ensure(
                identityMid.Arn == assumedArn,
                $"assumed-role credentials stopped authenticating as {Py.Repr(assumedArn)}, got {Py.Repr(identityMid.Arn)}");
            Ensure(
                identityMid.Account == identityEarly.Account,
                $"account changed mid-window: {Py.Repr(identityEarly.Account)} -> {Py.Repr(identityMid.Account)}");

            if (FidelityTime.Monotonic() >= windowEnd)
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        var credsAgain = (await AssumeRoleToleratingPropagationLag(
            sts,
            new AssumeRoleRequest
            {
                RoleArn = roleArn,
                RoleSessionName = Py.Head(FidelityContext.UniqueName("behav-sess-"), 64),
                DurationSeconds = 900,
            })).Credentials;
        var betweenS = FidelityTime.Monotonic() - issuedAt;
        // Each AssumeRole gets its own window, not one capped by an earlier session's expiration,
        // and its Expiration moves by no more than the time that passed between the two calls.
        var advanced = (At(credsAgain.Expiration) - expiration).TotalSeconds;
        Ensure(
            1 <= advanced && advanced <= betweenS + 2,
            $"a second AssumeRole issued {betweenS:F0}s later must expire that much later, got {advanced:F1}s ({Py.Repr(expiration)} -> {Py.Repr(At(credsAgain.Expiration))})");

        // Parameter validation is off so the request reaches the service; botocore's own shape
        // constraint (max=43200) would otherwise reject it locally against any target.
        var unvalidatedSts = ctx.Sts;
        var error = await ClientError(() => unvalidatedSts.AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = roleArn,
            RoleSessionName = Py.Head(FidelityContext.UniqueName("behav-sess-"), 64),
            DurationSeconds = RefusedDurationSeconds,
        }));
        Ensure(
            error == ("ValidationError", "1 validation error detected: Value '999999' at 'durationSeconds' failed to satisfy constraint: Member must have value less than or equal to 43200"),
            Py.Repr(error));
    }

    private static async Task<string> CreateAssumableRole(FidelityContext ctx)
    {
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var roleName = Py.Head(FidelityContext.UniqueName("sim2real-behav-role-"), 64);
        JsonNode? trustPolicy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{ctx.Account}:root" },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = Dumps(trustPolicy),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }));
        var roleArn = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName })).Role.Arn;
        await AssumeRoleToleratingPropagationLag(sts, new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = "probe", DurationSeconds = 900 });
        return roleArn;
    }

    /// <summary>
    /// AssumeRole, retrying only AccessDenied while trust-policy propagation settles. Propagation is not
    /// monotonic: one AssumeRole can succeed and the next still be denied.
    /// </summary>
    private static async Task<AssumeRoleResponse> AssumeRoleToleratingPropagationLag(AmazonSecurityTokenServiceClient sts, AssumeRoleRequest kwargs, double timeoutS = 30.0)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        AmazonServiceException? lastExc = null;

        while (FidelityTime.Monotonic() < deadline)
        {
            try
            {
                return await sts.AssumeRoleAsync(kwargs);
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "AccessDenied")
                {
                    throw;
                }

                lastExc = exc;
                await FidelityTime.Delay(TimeSpan.FromSeconds(2));
            }
        }

        throw Fail($"AssumeRole still denied after {timeoutS}s of propagation: {lastExc?.Message}");
    }

    private static AmazonSecurityTokenServiceClient StsClientWithCreds(FidelityContext ctx, Credentials creds)
    {
        return ctx.StsClient(credentials: creds);
    }

    /// <summary>
    /// (code, message) of the ClientError `fn` raises; AssertionError when it succeeds.
    /// </summary>
    private static Task<(string Code, string Message)> ClientError(Func<Task> fn) =>
        IamFidelity.Error(fn, "the call succeeded; expected a service-side rejection");
}
