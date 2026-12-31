// Translated from behavioral/sts/check_scoped_credentials_duration_seconds_range_rejected.py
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

/// <summary>sts.scoped-credentials-duration-seconds-range-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ScopedCredentialsDurationSecondsRangeRejected
{
    private const string Check = "scoped-credentials-duration-seconds-range-rejected";

    private const int SessionS = 900;
    private const int Floor = 1;
    private const int Ceiling = 129_600;
    private const int MarginS = 120;

    /// <summary>
    /// GetScopedCredentials refuses DurationSeconds 0 and 129601 with ValidationError naming the bound,
    /// issues credentials for 1 s, and judges 129600 against the session's lifetime instead
    /// (InsufficientSessionLifetime), so the range check admits both ends.
    /// </summary>
    [Test]
    [DisplayName("sts.scoped-credentials-duration-seconds-range-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var role = FidelityContext.UniqueName("sim2real-behav-scdur-");

        JsonNode? trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Sid"] = "SameAccountCallers",
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{ctx.Account}:root" },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        var roleArn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = role,
            AssumeRolePolicyDocument = Dumps(trust),
            MaxSessionDuration = 3600,
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role.Arn;

        async Task DropRole(string? name = null)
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

        ctx.OnCleanup(() => DropRole());

        JsonNode? allow = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = new JsonArray("sts:GetScopedCredentials", "sts:GetCallerIdentity"),
                ["Resource"] = "*",
            }),
        };
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = role, PolicyName = "narrow-own-session", PolicyDocument = Dumps(allow) });

        async Task DropInline(string? name = null)
        {
            name ??= role;
            try
            {
                await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = name, PolicyName = "narrow-own-session" });
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "NoSuchEntity")
                {
                    throw;
                }
            }
        }

        ctx.OnCleanup(() => DropInline());

        var assumed = await WhileDenied(
            ctx,
            () => sts.AssumeRoleAsync(new AssumeRoleRequest
            {
                RoleArn = roleArn,
                RoleSessionName = FidelityContext.UniqueName("sim2real-scdur-"),
                DurationSeconds = SessionS,
            }));
        var session = assumed.Credentials;
        var sessionArn = assumed.AssumedRoleUser.Arn;
        // Out-of-range values never leave a validating SDK, so this client sends them as written.
        var caller = ctx.StsClient(credentials: session);

        // The lower bound itself is granted, as a duration-only scope that adds no policy layer.
        var shortest = await WhileDenied(ctx, () => caller.GetScopedCredentialsAsync(new GetScopedCredentialsRequest { DurationSeconds = Floor }));
        Ensure(
            shortest.SessionInfo.Arn == sessionArn,
            $"scoped session ARN {Py.Repr(shortest.SessionInfo.Arn)}, calling session {Py.Repr(sessionArn)}");
        Ensure(shortest.ScopedPoliciesCount == 0, $"ScopedPoliciesCount {Py.Repr(shortest.ScopedPoliciesCount)}");
        var ahead = (At(session.Expiration) - At(shortest.Credentials.Expiration)).TotalSeconds;
        Ensure(ahead >= SessionS - MarginS, $"{Floor} s scoped credentials expire only {ahead:F0} s before their {SessionS} s session");

        var below = Floor - 1;
        var got = await Refused(() => caller.GetScopedCredentialsAsync(new GetScopedCredentialsRequest { DurationSeconds = below }));
        var want = ("ValidationError", $"1 validation error detected: Value '{below}' at 'durationSeconds' failed to satisfy constraint: Member must have value greater than or equal to {Floor}");
        Ensure(got == want, $"DurationSeconds {below}: expected {Py.Repr(want)}, got {Py.Repr(got)}");

        var above = Ceiling + 1;
        got = await Refused(() => caller.GetScopedCredentialsAsync(new GetScopedCredentialsRequest { DurationSeconds = above }));
        want = ("ValidationError", $"1 validation error detected: Value '{above}' at 'durationSeconds' failed to satisfy constraint: Member must have value less than or equal to {Ceiling}");
        Ensure(got == want, $"DurationSeconds {above}: expected {Py.Repr(want)}, got {Py.Repr(got)}");

        // The upper bound passes the range check and is refused only because no session lasts 36 hours.
        var (code, message) = await Refused(() => caller.GetScopedCredentialsAsync(new GetScopedCredentialsRequest { DurationSeconds = Ceiling }));
        var words = message.Split(" ").ToList();
        var stated = words.Count >= 2 ? words[^2] : "";
        Ensure(stated.All(char.IsAsciiDigit), $"DurationSeconds {Ceiling}: {Py.Repr(code)} {Py.Repr(message)} states no remaining lifetime");
        var expected = ("InsufficientSessionLifetime", $"The requested DurationSeconds exceeds the remaining lifetime of the calling session. Remaining session lifetime is {stated} seconds.");
        Ensure(expected == (code, message), $"DurationSeconds {Ceiling}: expected {Py.Repr(expected)}, got {Py.Repr((code, message))}");
        Ensure(
            0 < int.Parse(stated, CultureInfo.InvariantCulture) && int.Parse(stated, CultureInfo.InvariantCulture) <= SessionS,
            $"remaining lifetime {stated} s of a {SessionS} s session");

        // Effect of the refusals: the calling session is still unscoped and keeps its own identity.
        var me = await caller.GetCallerIdentityAsync(new GetCallerIdentityRequest());
        Ensure(me.Arn == sessionArn, $"caller ARN after refusals {Py.Repr(me.Arn)}, expected {Py.Repr(sessionArn)}");
    }

    /// <summary>
    /// The (code, message) a refused call raises; an accepted call fails the check.
    /// </summary>
    private static Task<(string Code, string Message)> Refused<T>(Func<Task<T>> call) =>
        IamFidelity.Error(call, answer => $"expected a refusal, the request was accepted: {Py.Repr(answer)}");

    /// <summary>
    /// Retry `call` while it answers AccessDenied, as a freshly written grant does until it spreads.
    /// </summary>
    private static async Task<T> WhileDenied<T>(FidelityContext ctx, Func<Task<T>> call, int attempts = 8)
    {
        var pause = 1.0;

        foreach (var n in Enumerable.Range(0, attempts))
        {
            try
            {
                return await call();
            }
            catch (AmazonServiceException exc)
            {
                double? left = ctx.TimeLeftSeconds;
                left = left ?? 600.0;

                if (exc.ErrorCode != "AccessDenied" || n == attempts - 1 || left < pause + 60)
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
