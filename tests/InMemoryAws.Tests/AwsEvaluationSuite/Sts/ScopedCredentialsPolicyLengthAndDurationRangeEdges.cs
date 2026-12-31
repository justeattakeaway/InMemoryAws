// Translated from behavioral/sts/check_scoped_credentials_policy_length_and_duration_range_edges.py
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

/// <summary>sts.scoped-credentials-policy-length-and-duration-range-edges</summary>
[Category("AwsEvaluationSuite")]
public sealed class ScopedCredentialsPolicyLengthAndDurationRangeEdges
{
    // A field, not a literal: the SDK's analyzer refuses the literal.
    private static readonly int RefusedDurationSeconds = DurationMax + 1;

    private const string Check = "scoped-credentials-policy-length-and-duration-range-edges";

    private const int PolicyMax = 2048;
    private const int DurationMax = 129_600;

    /// <summary>
    /// GetScopedCredentials issues credentials for a 2,048-character policy and refuses 2,049 as a length
    /// ValidationError; DurationSeconds 129600 passes range validation, 129601 does not.
    /// </summary>
    [Test]
    [DisplayName("sts.scoped-credentials-policy-length-and-duration-range-edges")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var role = FidelityContext.UniqueName("sim2real-behav-scoped-edge-");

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

        async Task DeleteRole(string? name = null)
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

        ctx.OnCleanup(() => DeleteRole());
        Ensure(roleArn == $"arn:aws:iam::{ctx.Account}:role/{role}", $"CreateRole returned an ARN of {roleArn.Length} chars");

        JsonNode? grant = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "sts:GetScopedCredentials", ["Resource"] = "*" }),
        };
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = role, PolicyName = "scope-own-session", PolicyDocument = Dumps(grant) });

        async Task DeleteGrant(string? name = null)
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

        ctx.OnCleanup(() => DeleteGrant());

        var assumed = await RetryDenied(
            ctx,
            () => sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = "edge-session" }));
        var sessionArn = assumed.AssumedRoleUser.Arn;
        Ensure(
            sessionArn == $"arn:aws:sts::{ctx.Account}:assumed-role/{role}/edge-session",
            $"AssumeRole returned an assumed-role ARN of {sessionArn.Length} chars");
        var creds = assumed.Credentials;
        var caller = ctx.StsClient(credentials: creds, maxAttempts: 1);

        // The maximum policy length is issued, and the scoped credentials keep the session's identity.
        var atMax = await RetryDenied(
            ctx,
            () => caller.GetScopedCredentialsAsync(new GetScopedCredentialsRequest { Policy = PaddedPolicy(PolicyMax) }));
        Ensure(atMax.ScopedPoliciesCount == 1, $"ScopedPoliciesCount {Py.Repr(atMax.ScopedPoliciesCount)}");
        Ensure(atMax.SessionInfo.Arn == sessionArn, "the scoped session ARN differs from the calling session");
        var scoped = atMax.Credentials;
        var who = await ctx.StsClient(credentials: scoped).GetCallerIdentityAsync(new GetCallerIdentityRequest());
        Ensure(who.Arn == sessionArn, "the scoped credentials resolve to a different principal");

        var over = PaddedPolicy(PolicyMax + 1);
        var got = await Refusal(() => caller.GetScopedCredentialsAsync(new GetScopedCredentialsRequest { Policy = over }));
        Ensure(
            got == ("ValidationError", $"1 validation error detected: Value '{over}' at 'policy' failed to satisfy constraint: Member must have length less than or equal to {PolicyMax}", 400),
            $"a {PolicyMax + 1}-character policy gave {Py.Repr(got.Item1)} ({got.Item3}): {Py.Repr(got.Item2[^120..])}");

        // The maximum duration passes range validation and then meets the one-hour session's lifetime.
        var (code, message, status) = await Refusal(() => caller.GetScopedCredentialsAsync(new GetScopedCredentialsRequest
        {
            DurationSeconds = DurationMax,
        }));
        var words = message.Split(" ").ToList();
        var remaining = words.Count > 1 ? words[^2] : "";
        Ensure(
            remaining.All(char.IsAsciiDigit) && 0 < int.Parse(remaining, CultureInfo.InvariantCulture) && int.Parse(remaining, CultureInfo.InvariantCulture) <= 3600,
            $"{Py.Repr(code)}: {Py.Repr(message)}");
        Ensure(
            (code, message, status) == ("InsufficientSessionLifetime", $"The requested DurationSeconds exceeds the remaining lifetime of the calling session. Remaining session lifetime is {remaining} seconds.", 400),
            $"DurationSeconds {DurationMax} gave {Py.Repr(code)} ({status}): {Py.Repr(message)}");

        got = await Refusal(() => caller.GetScopedCredentialsAsync(new GetScopedCredentialsRequest { DurationSeconds = RefusedDurationSeconds }));
        Ensure(
            got == ("ValidationError", $"1 validation error detected: Value '{DurationMax + 1}' at 'durationSeconds' failed to satisfy constraint: Member must have value less than or equal to {DurationMax}", 400),
            $"DurationSeconds {DurationMax + 1} gave {Py.Repr(got.Item1)} ({got.Item3}): {Py.Repr(got.Item2)}");
    }

    /// <summary>
    /// Code, message and HTTP status of the ClientError `call` raises; a success fails the check.
    /// </summary>
    private static async Task<(string, string, int)> Refusal(Func<Task<GetScopedCredentialsResponse>> call)
    {
        GetScopedCredentialsResponse answer = default!;
        try
        {
            answer = await call();
        }
        catch (AmazonServiceException exc)
        {
            var err = exc;
            return (err.ErrorCode, err.Message, (int)exc.StatusCode);
        }

        throw Fail($"the request was accepted instead of refused: ScopedPoliciesCount {Py.Repr(answer.ScopedPoliciesCount)}");
    }

    /// <summary>
    /// `call()`, repeated with backoff while a just-created role or grant still reads AccessDenied.
    /// </summary>
    private static async Task<T> RetryDenied<T>(FidelityContext ctx, Func<Task<T>> call, int attempts = 8)
    {
        var pause = 1.0;

        foreach (var attempt in Enumerable.Range(0, attempts))
        {
            try
            {
                return await call();
            }
            catch (AmazonServiceException exc)
            {
                double? left = ctx.TimeLeftSeconds;
                left = left ?? 300.0;

                if (exc.ErrorCode != "AccessDenied" || attempt == attempts - 1 || left < 60)
                {
                    throw;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 2, 16.0);
        }

        throw Fail("unreachable");
    }

    /// <summary>
    /// A valid scope-down policy allowing GetCallerIdentity, padded with spaces to `length` characters.
    /// </summary>
    private static string PaddedPolicy(int length)
    {
        var body = DumpsCompact(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "sts:GetCallerIdentity", ["Resource"] = "*" }),
        });
        var doc = body[..^1] + (new string(' ', length - body.Length)) + "}";
        Ensure(doc.Length == length && Truthy(JsonNode.Parse(doc)), $"padded policy is {doc.Length} characters");
        return doc;
    }
}
