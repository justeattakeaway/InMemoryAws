// Translated from behavioral/sts/check_scoped_credentials_cannot_outlive_the_calling_session.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Globalization;
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.scoped-credentials-cannot-outlive-the-calling-session</summary>
[Category("AwsEvaluationSuite")]
public sealed class ScopedCredentialsCannotOutliveTheCallingSession
{
    private const string Check = "scoped-credentials-cannot-outlive-the-calling-session";

    private const int ParentS = 1200;
    private const int GrantedS = 1000;
    private const int OverS = 60;
    private const int ToleranceS = 10;

    /// <summary>
    /// GetScopedCredentials refuses a DurationSeconds longer than the calling session's lifetime, stating
    /// the remaining seconds, and grants a shorter one above 900 s that the session outlives.
    /// </summary>
    [Test]
    [DisplayName("sts.scoped-credentials-cannot-outlive-the-calling-session")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var role = FidelityContext.UniqueName("sim2real-behav-scoped-life-");

        JsonNode? trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{ctx.Account}:root" },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        var roleArn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = role,
            AssumeRolePolicyDocument = Dumps(trust),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role.Arn;

        async Task RemoveRole(string? name = null)
        {
            name ??= role;
            try
            {
                await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = name });
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "NoSuchEntity")
                {
                    throw;
                }
            }
        }

        ctx.OnCleanup(() => RemoveRole());

        JsonNode? grant = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "sts:GetScopedCredentials", ["Resource"] = "*" }),
        };
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = role, PolicyName = "scope-own-session", PolicyDocument = Dumps(grant) });

        async Task RemoveGrant(string? name = null)
        {
            name ??= role;
            try
            {
                await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = name, PolicyName = "scope-own-session" });
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "NoSuchEntity")
                {
                    throw;
                }
            }
        }

        ctx.OnCleanup(() => RemoveGrant());

        Credentials session = (await UntilAllowed(
            ctx,
            () => sts.AssumeRoleAsync(new AssumeRoleRequest
            {
                RoleArn = roleArn,
                RoleSessionName = FidelityContext.UniqueName("sim2real-behav-life-"),
                DurationSeconds = ParentS,
            }),
            "AccessDenied")).Credentials;
        var caller = ctx.StsClient(credentials: session);
        var narrow = Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "sts:GetCallerIdentity", ["Resource"] = "*" }),
        });

        // The legal neighbour first: a duration inside the session's lifetime is granted.
        var granted = await UntilAllowed(
            ctx,
            () => caller.GetScopedCredentialsAsync(new GetScopedCredentialsRequest { Policy = narrow, DurationSeconds = GrantedS }),
            "AccessDenied");
        // Both expirations are the target's own: the session was issued for _PARENT_S and the scoped
        // credentials, issued later, for _GRANTED_S, so the session outlives them by at most the difference.
        var outlives = (At(session.Expiration) - At(granted.Credentials.Expiration)).TotalSeconds;
        Ensure(
            0 < outlives && outlives <= (ParentS - GrantedS) + ToleranceS,
            $"the session expires {outlives:F0} s after its {GrantedS} s scoped credentials");
        Ensure(granted.ScopedPoliciesCount == 1, $"ScopedPoliciesCount {Py.Repr(granted.ScopedPoliciesCount)}");

        // More than the session was ever issued for, and below 1800 s, so no fixed duration cap explains it.
        var asked = ParentS + OverS;
        var (code, message) = await Refusal(() => caller.GetScopedCredentialsAsync(new GetScopedCredentialsRequest
        {
            Policy = narrow,
            DurationSeconds = asked,
        }));
        // The refusal names the remaining seconds, which depend on when it is sent.
        var words = message.Split(" ").ToList();
        var stated = words.Count >= 2 ? words[^2] : "";
        Ensure(stated.All(char.IsAsciiDigit), $"{Py.Repr(code)}: {Py.Repr(message)} names no remaining lifetime");
        var expected = $"The requested DurationSeconds exceeds the remaining lifetime of the calling session. Remaining session lifetime is {stated} seconds.";
        Ensure(
            (code, message) == ("InsufficientSessionLifetime", expected),
            $"asking {asked} s of a {ParentS} s session gave {Py.Repr(code)}: {Py.Repr(message)}");
        // Sent after the grant, the refusal can state no more than the session had left at the grant.
        Ensure(
            0 < int.Parse(stated, CultureInfo.InvariantCulture) && int.Parse(stated, CultureInfo.InvariantCulture) <= Math.Min(ParentS, outlives + GrantedS + ToleranceS),
            $"the refusal states {stated} s remaining of a {ParentS} s session that outlived its {GrantedS} s scoped credentials by {outlives:F0} s");
    }

    /// <summary>
    /// Code and message of the ClientError `call` raises; returning normally is a failure.
    /// </summary>
    private static Task<(string Code, string Message)> Refusal<T>(Func<Task<T>> call) =>
        IamFidelity.Error(call, answer => $"the request was accepted instead of refused: {Py.Repr(answer)}");

    /// <summary>
    /// Repeat `call` while it fails with `code`, the answer a not yet propagated grant gives.
    /// </summary>
    private static async Task<T> UntilAllowed<T>(FidelityContext ctx, Func<Task<T>> call, string code, int tries = 8)
    {
        var pause = 1.0;

        foreach (var n in Enumerable.Range(0, tries))
        {
            try
            {
                return await call();
            }
            catch (AmazonServiceException exc)
            {
                double? left = ctx.TimeLeftSeconds;
                left = left ?? 600.0;

                if (exc.ErrorCode != code || n == tries - 1 || left < pause + 60)
                {
                    throw;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 2, 16.0);
        }

        throw Fail("unreachable");
    }
}
