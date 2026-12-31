// Translated from behavioral/sts/check_chained_assume_role_drops_the_caller_session_policy_while_scoped_credentials_keep_it.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.chained-assume-role-drops-the-caller-session-policy-while-scoped-credentials-keep-it</summary>
[Category("AwsEvaluationSuite")]
public sealed class ChainedAssumeRoleDropsTheCallerSessionPolicyWhileScopedCredentialsKeepIt
{
    private const string Check = "chained-assume-role-drops-the-caller-session-policy-while-scoped-credentials-keep-it";

    private static readonly Regex Denial = new Regex(@"(?<head>.+?) Go to (?<link>https://\S+) for complete details, or call the GetRequestAuthorizationDetails API with the following authorization id: (?<auth>[A-Za-z0-9]+)", RegexOptions.CultureInvariant);

    /// <summary>
    /// A role session chained with AssumeRole carries only its own session policy, so it gains an action
    /// the caller's session policy withheld, while GetScopedCredentials with the same policy keeps the
    /// caller's session policy as a layer and so allows neither action.
    /// </summary>
    [Test]
    [DisplayName("sts.chained-assume-role-drops-the-caller-session-policy-while-scoped-credentials-keep-it")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var trust = Doc(new JsonObject
        {
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{ctx.Account}:root" },
            ["Action"] = "sts:AssumeRole",
        });
        List<IamTag> marker = [new IamTag { Key = "sim2real", Value = Check }];

        var targetName = FidelityContext.UniqueName("sim2real-chain-target-");
        var targetArn = (await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = targetName, AssumeRolePolicyDocument = trust, Tags = marker })).Role.Arn;
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = targetName }), "NoSuchEntity"));
        JsonNode? reads = new JsonObject
        {
            ["Effect"] = "Allow",
            ["Action"] = new JsonArray("iam:GetRole", "iam:ListRoleTags"),
            ["Resource"] = targetArn,
        };
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = targetName,
            PolicyName = "reads",
            PolicyDocument = Doc(reads?.DeepClone()),
        });
        ctx.OnCleanup(Teardown(
            () => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = targetName, PolicyName = "reads" }),
            "NoSuchEntity"));

        var originName = FidelityContext.UniqueName("sim2real-chain-origin-");
        await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = originName, AssumeRolePolicyDocument = trust, Tags = marker });
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = originName }), "NoSuchEntity"));
        var originGrants = Doc(
            reads?.DeepClone(),
            new JsonObject { ["Effect"] = "Allow", ["Action"] = "sts:AssumeRole", ["Resource"] = targetArn },
            new JsonObject { ["Effect"] = "Allow", ["Action"] = "sts:GetScopedCredentials", ["Resource"] = "*" });
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = originName, PolicyName = "grants", PolicyDocument = originGrants });
        ctx.OnCleanup(Teardown(
            () => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = originName, PolicyName = "grants" }),
            "NoSuchEntity"));

        // The caller's session policy keeps GetRole and the two credential calls, and withholds ListRoleTags.
        var callerPolicy = Doc(
            new JsonObject { ["Effect"] = "Allow", ["Action"] = "iam:GetRole", ["Resource"] = targetArn },
            new JsonObject { ["Effect"] = "Allow", ["Action"] = new JsonArray("sts:AssumeRole", "sts:GetScopedCredentials"), ["Resource"] = "*" });
        // The second policy keeps only ListRoleTags.
        var secondPolicy = Doc(new JsonObject { ["Effect"] = "Allow", ["Action"] = "iam:ListRoleTags", ["Resource"] = targetArn });

        var callerSession = FidelityContext.UniqueName("caller-");
        var first = await UntilAdmitted(
            ctx,
            () => sts.AssumeRoleAsync(new AssumeRoleRequest
            {
                RoleArn = $"arn:aws:iam::{ctx.Account}:role/{originName}",
                RoleSessionName = callerSession,
                Policy = callerPolicy,
            }),
            "AccessDenied");
        var callerArn = first.AssumedRoleUser.Arn;
        Ensure(
            callerArn == $"arn:aws:sts::{ctx.Account}:assumed-role/{originName}/{callerSession}",
            $"caller session ARN of length {callerArn.Length} does not name the role and session");
        var callerIam = ctx.IamClient(credentials: first.Credentials);
        var callerSts = ctx.StsClient(credentials: first.Credentials);

        // Positive control: the caller reads the role, so its role policy is in force.
        var seen = await UntilAdmitted(ctx, () => callerIam.GetRoleAsync(new GetRoleRequest { RoleName = targetName }), "AccessDenied");
        Ensure(seen.Role.Arn == targetArn, $"GetRole returned {Py.Repr(seen.Role.Arn)}");
        var (code, message) = await Refusal(() => callerIam.ListRoleTagsAsync(new ListRoleTagsRequest { RoleName = targetName }));
        Ensure(
            (code, message) == ("AccessDenied", SessionDenial(message, callerArn, "ListRoleTags", targetName)),
            $"caller ListRoleTags gave {Py.Repr(code)}: {Py.Repr(message)}");

        // AssumeRole from the caller: the new session's policies replace the caller's.
        var chainedSession = FidelityContext.UniqueName("chained-");
        var second = await UntilAdmitted(
            ctx,
            () => callerSts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = targetArn, RoleSessionName = chainedSession, Policy = secondPolicy }),
            "AccessDenied");
        var chainedArn = second.AssumedRoleUser.Arn;
        Ensure(
            chainedArn == $"arn:aws:sts::{ctx.Account}:assumed-role/{targetName}/{chainedSession}",
            $"chained session ARN of length {chainedArn.Length} does not name the target role and session");
        var chainedIam = ctx.IamClient(credentials: second.Credentials);
        List<IamTag> listed = ((await UntilAdmitted(
            ctx,
            () => chainedIam.ListRoleTagsAsync(new ListRoleTagsRequest { RoleName = targetName }),
            "InvalidClientTokenId",
            "AccessDenied")).Tags ?? []);
        Ensure(Py.Equal(listed, marker), $"chained session ListRoleTags returned {Py.Repr(listed)}, expected {Py.Repr(marker)}");
        (code, message) = await Refusal(() => chainedIam.GetRoleAsync(new GetRoleRequest { RoleName = targetName }));
        Ensure(
            (code, message) == ("AccessDenied", SessionDenial(message, chainedArn, "GetRole", targetName)),
            $"chained session GetRole gave {Py.Repr(code)}: {Py.Repr(message)}");

        // GetScopedCredentials from the caller with the same policy: a layer on top of the caller's.
        var scoped = await callerSts.GetScopedCredentialsAsync(new GetScopedCredentialsRequest { Policy = secondPolicy });
        Ensure(scoped.ScopedPoliciesCount == 1, $"ScopedPoliciesCount {Py.Repr(scoped.ScopedPoliciesCount)}");
        Ensure(scoped.SessionInfo.Arn == callerArn, $"scoped SessionInfo.Arn of length {scoped.SessionInfo.Arn.Length} is not the caller's");
        var scopedIam = ctx.IamClient(credentials: scoped.Credentials);
        var scopedSts = ctx.StsClient(credentials: scoped.Credentials);
        var who = await UntilAdmitted(ctx, () => scopedSts.GetCallerIdentityAsync(new GetCallerIdentityRequest()), "InvalidClientTokenId");
        Ensure(who.Arn == callerArn, $"scoped credentials act as an ARN of length {who.Arn.Length}");
        (code, message) = await Refusal(() => scopedIam.ListRoleTagsAsync(new ListRoleTagsRequest { RoleName = targetName }));
        Ensure(
            (code, message) == ("AccessDenied", SessionDenial(message, callerArn, "ListRoleTags", targetName)),
            $"scoped ListRoleTags gave {Py.Repr(code)}: {Py.Repr(message)}");
        (code, message) = await Refusal(() => scopedIam.GetRoleAsync(new GetRoleRequest { RoleName = targetName }));
        Ensure(
            (code, message) == ("AccessDenied", SessionDenial(message, callerArn, "GetRole", targetName)),
            $"scoped GetRole gave {Py.Repr(code)}: {Py.Repr(message)}");

        // Neither derived credential changed what the caller and the chained session may do.
        var again = (await callerIam.GetRoleAsync(new GetRoleRequest { RoleName = targetName })).Role.Arn;
        Ensure(again == targetArn, $"caller GetRole afterwards returned {Py.Repr(again)}");
        var relisted = ((await chainedIam.ListRoleTagsAsync(new ListRoleTagsRequest { RoleName = targetName })).Tags ?? []);
        Ensure(Py.Equal(relisted, marker), $"chained ListRoleTags afterwards returned {Py.Repr(relisted)}");
    }

    /// <summary>
    /// (code, message) of the error `fn` raises; a success raises AssertionError.
    /// </summary>
    private static Task<(string Code, string Message)> Refusal<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, outValue => $"expected a refusal, the call returned {Py.Repr(outValue)}");

    /// <summary>
    /// Call `fn` again while it answers one of `codes`, which a new role, policy or key gives until it
    /// applies.
    /// </summary>
    private static async Task<T> UntilAdmitted<T>(FidelityContext ctx, Func<Task<T>> fn, params string[] codes)
    {
        var pause = 1.0;

        foreach (var attempt in Enumerable.Range(0, 10))
        {
            try
            {
                return await fn();
            }
            catch (AmazonServiceException exc)
            {
                double? left = ctx.TimeLeftSeconds;
                left = left ?? 300.0;

                if (!codes.Contains(exc.ErrorCode) || attempt == 9 || left < pause + 30)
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
    /// The AccessDenied text for an action no session policy allows, rebuilt from known values; only the
    /// console link and the per-request authorization id are carried over from `message`.
    /// </summary>
    private static string SessionDenial(string message, string caller, string action, string role)
    {
        var parts = Py.FullMatch(Denial, message);
        Ensure(parts.Success, $"AccessDenied message of {message.Length} chars has no link and authorization id");
        var head = $"User: {caller} is not authorized to perform: iam:{action} on resource: role {role} because no session policy allows the iam:{action} action.";
        return $"{head} Go to {parts.Groups["link"].Value} for complete details, or call the GetRequestAuthorizationDetails API with the following authorization id: {parts.Groups["auth"].Value}";
    }

    private static string Doc(params JsonNode?[] statements)
    {
        return Dumps(new JsonObject { ["Version"] = "2012-10-17", ["Statement"] = ToJson(statements.ToList()) });
    }
}
