// Translated from behavioral/iam__sts/check_recursive_scoped_credentials_keep_the_parent_session_token_issue_time.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.IamSts;

/// <summary>iam__sts.recursive-scoped-credentials-keep-the-parent-session-token-issue-time</summary>
[Category("AwsEvaluationSuite")]
public sealed class RecursiveScopedCredentialsKeepTheParentSessionTokenIssueTime
{
    private const string Check = "recursive-scoped-credentials-keep-the-parent-session-token-issue-time";

    private const int RoleSessionS = 3600;
    private const int FirstLayerS = 1500;
    private const int SecondLayerS = 1200;
    // The cutoff sits this far after the early session was issued, and the late calls wait this far past it.
    private const int CutoffAfterIssueS = 20;
    private const int MarginPastCutoffS = 10;
    private const string GatedPolicy = "issued-before-cutoff";

    /// <summary>
    /// Credentials from GetScopedCredentials, and from a second call made with those, keep the
    /// aws:TokenIssueTime of the role session they scope down, so a cutoff that admits that session admits
    /// both layers while it refuses a session issued after the cutoff and that session's layer. Reference:
    /// https://docs.aws.amazon.com/IAM/latest/UserGuide/id_credentials_temp_control-access_getscopedcredentials.html
    /// </summary>
    [Test]
    [DisplayName("iam__sts.recursive-scoped-credentials-keep-the-parent-session-token-issue-time")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sts = ctx.Sts;

        var role = FidelityContext.UniqueName("sim2real-xsvc-tit-");
        JsonNode? trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:{await Partition(ctx, sts)}:iam::{ctx.Account}:root" },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        var roleArn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = role,
            AssumeRolePolicyDocument = Dumps(trust),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role.Arn;
        Ensure(
            Py.FullMatch($@"arn:aws[a-z-]*:iam::{ctx.Account}:role/{Regex.Escape(role)}", roleArn).Success,
            $"the role ARN has length {roleArn.Length} and does not name the role created");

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

        async Task DeleteInline(string? name = null, string policy = GatedPolicy)
        {
            name ??= role;
            try
            {
                await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = name, PolicyName = policy });
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "NoSuchEntity")
                {
                    throw;
                }
            }
        }

        ctx.OnCleanup(() => DeleteInline());

        // The role's one inline policy: scoping is always allowed, GetRole only before `cutoff`.
        async Task Gate(string? cutoff)
        {
            List<JsonNode?> statements = [new JsonObject { ["Effect"] = "Allow", ["Action"] = "sts:GetScopedCredentials", ["Resource"] = "*" }];

            if (cutoff is not null)
            {
                statements.Add(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Action"] = "iam:GetRole",
                    ["Resource"] = roleArn,
                    ["Condition"] = new JsonObject { ["DateLessThan"] = new JsonObject { ["aws:TokenIssueTime"] = cutoff } },
                });
            }

            await iam.PutRolePolicyAsync(new PutRolePolicyRequest
            {
                RoleName = role,
                PolicyName = GatedPolicy,
                PolicyDocument = Dumps(new JsonObject { ["Version"] = "2012-10-17", ["Statement"] = ToJson(statements) }),
            });
        }

        await Gate(null);

        var earlySession = FidelityContext.UniqueName("sim2real-early-");
        var early = await UntilOk(
            ctx,
            () => sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = earlySession, DurationSeconds = RoleSessionS }),
            "AccessDenied");
        var earlyCreds = early.Credentials;
        var earlyArn = early.AssumedRoleUser.Arn;
        AssertSessionArn(ctx, earlyArn, role, earlySession);
        var earlyIssued = IssuedAt(earlyCreds, RoleSessionS);
        var cutoff = earlyIssued + TimeSpan.FromSeconds(CutoffAfterIssueS);
        await Gate(cutoff.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture));

        // fixed-wait: the clock must pass the cutoff before the late session and the layers are issued.
        var readyAt = FidelityTime.Monotonic() + CutoffAfterIssueS + MarginPastCutoffS;

        while (FidelityTime.Monotonic() < readyAt)
        {
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        var scope = Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = new JsonArray("iam:GetRole", "sts:GetScopedCredentials"),
                ["Resource"] = "*",
            }),
        });
        var earlySts = ctx.StsClient(credentials: earlyCreds);
        var first = await earlySts.GetScopedCredentialsAsync(new GetScopedCredentialsRequest { Policy = scope, DurationSeconds = FirstLayerS });
        var firstSts = ctx.StsClient(credentials: first.Credentials);
        var second = await UntilOk(
            ctx,
            () => firstSts.GetScopedCredentialsAsync(new GetScopedCredentialsRequest { Policy = scope, DurationSeconds = SecondLayerS }),
            "InvalidClientTokenId");

        foreach (var (label, resp, dur, count) in new[] { ("first layer", first, FirstLayerS, 1), ("second layer", second, SecondLayerS, 2) })
        {
            var called = IssuedAt(resp.Credentials, dur);
            Ensure(
                called > cutoff,
                $"the {label} was requested at {called.ToString("O", System.Globalization.CultureInfo.InvariantCulture)}, not after the cutoff {cutoff.ToString("O", System.Globalization.CultureInfo.InvariantCulture)}");
            Ensure(
                resp.ScopedPoliciesCount == count,
                $"the {label} reports ScopedPoliciesCount {Py.Repr(resp.ScopedPoliciesCount)}, expected {count}");
            Ensure(
                resp.SessionInfo.Arn == earlyArn,
                $"the {label} names a session ARN of length {resp.SessionInfo.Arn.Length}, not the early session's");
        }

        var lateSession = FidelityContext.UniqueName("sim2real-late-");
        var late = await sts.AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = roleArn,
            RoleSessionName = lateSession,
            DurationSeconds = RoleSessionS,
        });
        var lateCreds = late.Credentials;
        var lateArn = late.AssumedRoleUser.Arn;
        AssertSessionArn(ctx, lateArn, role, lateSession);
        var lateIssued = IssuedAt(lateCreds, RoleSessionS);
        Ensure(
            lateIssued > cutoff,
            $"the late session was issued at {lateIssued.ToString("O", System.Globalization.CultureInfo.InvariantCulture)}, not after the cutoff {cutoff.ToString("O", System.Globalization.CultureInfo.InvariantCulture)}");
        var lateLayer = await ctx.StsClient(credentials: lateCreds).GetScopedCredentialsAsync(new GetScopedCredentialsRequest { Policy = scope });
        Ensure(lateLayer.ScopedPoliciesCount == 1, $"the late session's layer reports ScopedPoliciesCount {Py.Repr(lateLayer.ScopedPoliciesCount)}");

        // Positive control, and the barrier for the gated policy to apply: the early session reads the role.
        var got = await UntilOk(
            ctx,
            () => ctx.IamClient(credentials: earlyCreds).GetRoleAsync(new GetRoleRequest { RoleName = role }),
            "AccessDenied");
        Ensure(got.Role.Arn == roleArn, "GetRole with the early session returned another role");

        foreach (var (label, creds) in new[] { ("first layer", first.Credentials), ("second layer", second.Credentials) })
        {
            var read = await UntilOk(
                ctx,
                () => ctx.IamClient(credentials: creds).GetRoleAsync(new GetRoleRequest { RoleName = role }),
                "InvalidClientTokenId");
            Ensure(read.Role.Arn == roleArn, $"GetRole with the {label} returned another role, length {read.Role.Arn.Length}");
        }

        foreach (var (label, creds) in new[] { ("late session", lateCreds), ("late session's layer", lateLayer.Credentials) })
        {
            var (code, message) = await SettledRefusal(
                ctx,
                () => ctx.IamClient(credentials: creds).GetRoleAsync(new GetRoleRequest { RoleName = role }));
            Ensure(
                (code, message) == ("AccessDenied", IdentityDenial(message, lateArn, role)),
                $"GetRole with the {label}, issued after the cutoff, gave {Py.Repr(code)}: {Py.Repr(message)}");
        }

        // The early layers still read the role after the late refusals, so the gate holds per session.
        var again = await ctx.IamClient(credentials: second.Credentials).GetRoleAsync(new GetRoleRequest { RoleName = role });
        Ensure(again.Role.RoleName == role, $"second layer now reads {Py.Repr(again.Role.RoleName)}");
    }

    /// <summary>
    /// (code, message) of the ClientError `fn` raises; a success is an assertion failure.
    /// </summary>
    private static Task<(string Code, string Message)> Refusal<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, outValue => $"the call was expected to be refused and returned {Py.Repr(outValue)}");

    /// <summary>
    /// `_refusal(fn)`, asked again with backoff while IAM does not yet accept the new credentials.
    /// </summary>
    private static async Task<(string, string)> SettledRefusal(FidelityContext ctx, Func<Task<GetRoleResponse>> fn)
    {
        var pause = 1.0;

        string message = "";
        string code = "";
        foreach (var _ in Enumerable.Range(0, 8))
        {
            (code, message) = await Refusal(fn);
            double? remaining = ctx.TimeLeftSeconds;

            if (code != "InvalidClientTokenId" || (remaining is not null && remaining < pause + 45))
            {
                return (code, message);
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 2, 15.0);
        }

        return (code, message);
    }

    /// <summary>
    /// The implicit-deny text for iam:GetRole on `role`; only the console link and the authorization id AWS
    /// mints per request are read back from `message`.
    /// </summary>
    private static string IdentityDenial(string message, string sessionArn, string role)
    {
        var tail = Py.Search(@" Go to (\S+) for complete details, or call the GetRequestAuthorizationDetails API with the following authorization id: (\S+)$", message);
        var (link, auth) = tail.Success ? (tail.Groups[1].Value, tail.Groups[2].Value) : ("<missing>", "<missing>");
        return $"User: {sessionArn} is not authorized to perform: iam:GetRole on resource: role {role} because no identity-based policy allows the iam:GetRole action. Go to {link} for complete details, or call the GetRequestAuthorizationDetails API with the following authorization id: {auth}";
    }

    /// <summary>
    /// `fn()` retried with backoff while it raises `code`, for a role or policy still propagating.
    /// </summary>
    private static async Task<T> UntilOk<T>(FidelityContext ctx, Func<Task<T>> fn, string code, int attempts = 9)
    {
        var pause = 1.0;

        foreach (var n in Enumerable.Range(0, attempts))
        {
            try
            {
                return await fn();
            }
            catch (AmazonServiceException exc)
            {
                double? remaining = ctx.TimeLeftSeconds;
                var shortValue = remaining is not null && remaining < pause + 45;

                if (exc.ErrorCode != code || n == attempts - 1 || shortValue)
                {
                    throw;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 2, 15.0);
        }

        throw Fail("retry loop exited without a result");
    }

    /// <summary>
    /// The partition of the calling principal's ARN, for a trust principal named before any role exists.
    /// </summary>
    private static async Task<string> Partition(FidelityContext ctx, AmazonSecurityTokenServiceClient sts)
    {
        var arn = (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Arn;
        var found = Py.FullMatch($@"arn:(aws[a-z-]*):(?:iam|sts)::{ctx.Account}:\S+", arn);
        Ensure(found.Success, $"the caller ARN has length {arn.Length} and is not an IAM or STS ARN of this account");
        return found.Groups[1].Value;
    }

    /// <summary>
    /// An AssumeRole session ARN names this account, the role and the session name sent.
    /// </summary>
    private static void AssertSessionArn(FidelityContext ctx, string arn, string role, string session)
    {
        Ensure(
            Py.FullMatch($@"arn:aws[a-z-]*:sts::{ctx.Account}:assumed-role/{Regex.Escape(role)}/{Regex.Escape(session)}", arn).Success,
            $"the session ARN has length {arn.Length} and does not name the role and session sent");
    }

    /// <summary>
    /// The instant STS issued `creds`, read from the expiration it set `duration_s` later.
    /// </summary>
    private static DateTimeOffset IssuedAt(Credentials creds, int durationS)
    {
        return At(creds.Expiration) - TimeSpan.FromSeconds(durationS);
    }
}
