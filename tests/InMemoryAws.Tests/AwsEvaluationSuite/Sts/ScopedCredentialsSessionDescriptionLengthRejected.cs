// Translated from behavioral/sts/check_scoped_credentials_session_description_length_rejected.py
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

/// <summary>sts.scoped-credentials-session-description-length-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ScopedCredentialsSessionDescriptionLengthRejected
{
    private const string Check = "scoped-credentials-session-description-length-rejected";

    private const int Shortest = 2;
    private const int Longest = 256;
    private static readonly string Scope = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "sts:GetCallerIdentity", ["Resource"] = "*" }),
    });

    /// <summary>
    /// GetScopedCredentials refuses a ScopedSessionDescription of 257 or of 1 character with
    /// ValidationError naming the bound, and scopes the session with one of 256 or 2 characters, whose
    /// credentials then sign as the same session.
    /// </summary>
    [Test]
    [DisplayName("sts.scoped-credentials-session-description-length-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var role = FidelityContext.UniqueName("sim2real-behav-scdesc-");

        var trust = Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{ctx.Account}:root" },
                ["Action"] = "sts:AssumeRole",
            }),
        });
        var roleArn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = role,
            AssumeRolePolicyDocument = trust,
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

        var permissions = Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = new JsonArray("sts:GetScopedCredentials", "sts:GetCallerIdentity"),
                ["Resource"] = "*",
            }),
        });
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = role, PolicyName = "scope-down-self", PolicyDocument = permissions });

        async Task RemovePermissions(string? name = null)
        {
            name ??= role;
            try
            {
                await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = name, PolicyName = "scope-down-self" });
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "NoSuchEntity")
                {
                    throw;
                }
            }
        }

        ctx.OnCleanup(() => RemovePermissions());

        var session = await RetryAccessDenied(
            ctx,
            () => sts.AssumeRoleAsync(new AssumeRoleRequest
            {
                RoleArn = roleArn,
                RoleSessionName = FidelityContext.UniqueName("sim2real-scdesc-"),
                DurationSeconds = 900,
            }));
        var sessionArn = session.AssumedRoleUser.Arn;
        // A too-short description is caught by a validating SDK before it is sent.
        var raw = SignedAs(ctx, session.Credentials, validate: false);

        foreach (var (n, side, bound) in new[] { (Longest + 1, "less", Longest), (Shortest - 1, "greater", Shortest) })
        {
            var text = Describe(n);
            var got = await CodeAndMessage(() => raw.GetScopedCredentialsAsync(new GetScopedCredentialsRequest
            {
                Policy = Scope,
                ScopedSessionDescription = text,
            }));
            var want = ("ValidationError", $"1 validation error detected: Value '{text}' at 'scopedSessionDescription' failed to satisfy constraint: Member must have length {side} than or equal to {bound}");
            Ensure(got == want, $"{n}-character description: expected {Py.Repr(want)}, got {Py.Repr(got)}");
        }

        foreach (var n in new[] { Longest, Shortest })
        {
            var scoped = await RetryAccessDenied(
                ctx,
                () => raw.GetScopedCredentialsAsync(new GetScopedCredentialsRequest { Policy = Scope, ScopedSessionDescription = Describe(n) }));
            Ensure(scoped.ScopedPoliciesCount == 1, $"{n}-character description: ScopedPoliciesCount {Py.Repr(scoped.ScopedPoliciesCount)}");
            Ensure(
                scoped.SessionInfo.Arn == sessionArn,
                $"{n}-character description: scoped ARN {Py.Repr(scoped.SessionInfo.Arn)}, session {Py.Repr(sessionArn)}");
            var who = await RetryAccessDenied(ctx, () => SignedAs(ctx, scoped.Credentials).GetCallerIdentityAsync(new GetCallerIdentityRequest()));
            Ensure(
                who.Arn == sessionArn,
                $"{n}-character description: scoped credentials sign as {Py.Repr(who.Arn)}, expected {Py.Repr(sessionArn)}");
        }
    }

    /// <summary>
    /// A description of exactly `n` characters from the member's allowed set, spaces included.
    /// </summary>
    private static string Describe(int n)
    {
        return Py.Head(Repeat("nightly report job #7 ", (n / 22) + 1), n);
    }

    /// <summary>
    /// The refusal `call` raises; succeeding is itself a failure.
    /// </summary>
    private static Task<(string Code, string Message)> CodeAndMessage<T>(Func<Task<T>> call) =>
        IamFidelity.Error(call, issued => $"the request should have been refused but was granted: {Py.Repr(issued)}");

    /// <summary>
    /// `call`, repeated with backoff while a just-attached permission still answers AccessDenied.
    /// </summary>
    private static async Task<T> RetryAccessDenied<T>(FidelityContext ctx, Func<Task<T>> call, int attempts = 8)
    {
        var wait = 1.0;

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

                if (exc.ErrorCode != "AccessDenied" || n == attempts - 1 || left < wait + 60)
                {
                    throw;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(wait));
            wait = Math.Min(wait * 2, 16.0);
        }

        throw Fail("unreachable");
    }

    /// <summary>
    /// An STS client that signs with the temporary `creds` an STS call returned.
    /// </summary>
    private static AmazonSecurityTokenServiceClient SignedAs(FidelityContext ctx, Credentials creds, bool validate = true)
    {
        return ctx.StsClient(credentials: creds);
    }
}
