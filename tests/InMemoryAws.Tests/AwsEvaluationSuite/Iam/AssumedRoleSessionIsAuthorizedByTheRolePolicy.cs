// Translated from behavioral/iam/check_assumed_role_session_is_authorized_by_the_role_policy.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.assumed-role-session-is-authorized-by-the-role-policy</summary>
[Category("AwsEvaluationSuite")]
public sealed class AssumedRoleSessionIsAuthorizedByTheRolePolicy
{
    private const string Check = "assumed-role-session-is-authorized-by-the-role-policy";

    private const string DenyAllArn = "arn:aws:iam::aws:policy/AWSDenyAll";
    private const string AllowPolicy = "sim2real-behav-rsess-allow-list";

    // An AccessDenied ends with a pointer to a server-minted, per-request authorization id, given
    // twice (in a console URL and on its own); every other character is pinned.
    private const string AuthzTail = "\\. Go to https://[a-z0-9-]+\\.console\\.aws\\.amazon\\.com/iam/home\\?region=[a-z0-9-]+#/authorization-details/(\\w+) for complete details, or call the GetRequestAuthorizationDetails API with the following authorization id: \\1";

    /// <summary>
    /// A session from sts:AssumeRole is authorized by its role's policy alone: the deny-all role's session
    /// gets AccessDenied with the exact message while the allow-scoped role's session succeeds at the same
    /// call, and each session's GetCallerIdentity ARN names its assumed role.
    /// </summary>
    [Test]
    [DisplayName("iam.assumed-role-session-is-authorized-by-the-role-policy")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var accountId = (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;
        var trust = TrustAccountRoot(accountId);

        var roleDeny = FidelityContext.UniqueName("sim2real-behav-rsess-deny-");
        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleDeny,
            AssumeRolePolicyDocument = trust,
            Path = "/",
            Tags = [new IamTag { Key = "sim2real-check", Value = Check }],
        });
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleDeny }));
        await iam.AttachRolePolicyAsync(new AttachRolePolicyRequest { RoleName = roleDeny, PolicyArn = DenyAllArn });
        ctx.OnCleanup(() => iam.DetachRolePolicyAsync(new DetachRolePolicyRequest { RoleName = roleDeny, PolicyArn = DenyAllArn }));
        // A named dependency, asserted rather than silently worked around: "the emulator ships no
        // AWS-managed policies" is itself a fidelity gap.
        var attached = ((await iam.ListAttachedRolePoliciesAsync(new ListAttachedRolePoliciesRequest { RoleName = roleDeny })).AttachedPolicies ?? []);
        Ensure(
            (attached.Select(p => p.PolicyArn).ToList()).SequenceEqual([DenyAllArn]),
            $"the AWS-managed {DenyAllArn} must be attached to {Py.Repr(roleDeny)} before its session is probed; ListAttachedRolePolicies reported {Py.Repr(attached)}");

        var roleAllow = FidelityContext.UniqueName("sim2real-behav-rsess-allow-");
        var roleAllowArn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleAllow,
            AssumeRolePolicyDocument = trust,
            Path = "/",
            Tags = [new IamTag { Key = "sim2real-check", Value = Check }],
        })).Role.Arn;
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleAllow }));
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = roleAllow,
            PolicyName = AllowPolicy,
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Action"] = "iam:ListAttachedRolePolicies",
                    ["Resource"] = roleAllowArn,
                }),
            }),
        });
        ctx.OnCleanup(() => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = roleAllow, PolicyName = AllowPolicy }));

        var allowCreds = await Assume(sts, roleAllowArn, "sim2real-behav-rsess-allow", BudgetS(ctx, 90.0));
        var denyCreds = await Assume(
            sts,
            (await iam.GetRoleAsync(new GetRoleRequest { RoleName = roleDeny })).Role.Arn,
            "sim2real-behav-rsess-deny",
            BudgetS(ctx, 90.0));

        // --- Both sessions must provably BE their own role, not the harness's identity leaking through.
        var allowArn = (await ctx.StsClient(credentials: allowCreds).GetCallerIdentityAsync(new GetCallerIdentityRequest())).Arn;
        Ensure(
            allowArn.StartsWith($"arn:aws:sts::{accountId}:assumed-role/{roleAllow}/", StringComparison.Ordinal),
            $"the allow session must be an assumed-role principal for {Py.Repr(roleAllow)}; GetCallerIdentity returned {Py.Repr(allowArn)}");
        var denyArn = (await ctx.StsClient(credentials: denyCreds).GetCallerIdentityAsync(new GetCallerIdentityRequest())).Arn;
        Ensure(
            denyArn.StartsWith($"arn:aws:sts::{accountId}:assumed-role/{roleDeny}/", StringComparison.Ordinal),
            $"the deny session must be an assumed-role principal for {Py.Repr(roleDeny)}; GetCallerIdentity returned {Py.Repr(denyArn)}");

        // --- Positive control: the allow-scoped session succeeds, and returns the grant that permitted
        // it, so the operation itself is demonstrably reachable for a session principal. The role's
        // permission policy replicates per-replica after AssumeRole already succeeded on the trust
        // policy, and IAM reports neither as effective, so this is a bounded poll on the granted call
        // and raises rather than skipping if it never converges.
        var asAllow = ctx.IamClient(credentials: allowCreds);
        var permitted = await Poll(
            () => TryListAttached(asAllow, roleAllow),
            r => r.Item1 == "OK",
            BudgetS(ctx, 90.0),
            intervalS: 3,
            description: "the allow role's inline grant becomes effective for its session");
        Ensure(
            permitted.Item1 == "OK",
            $"the allow role grants iam:ListAttachedRolePolicies on itself, so its session must succeed; got {Py.Repr(permitted.Item1)}");
        Ensure(
            Py.Equal(permitted.Item2, Array.Empty<object>()),
            $"{Py.Repr(roleAllow)} carries an INLINE policy only, so its attached-policy list must be empty while the call itself succeeds; got {Py.Repr(permitted.Item2)}");

        // --- The identical operation, one variable changed: which role the session came from.
        var asDeny = ctx.IamClient(credentials: denyCreds);
        var denied = await ErrorCode(() => asDeny.ListAttachedRolePoliciesAsync(new ListAttachedRolePoliciesRequest { RoleName = roleAllow }));
        var deniedMsg = await DenialMessage(() => asDeny.ListAttachedRolePoliciesAsync(new ListAttachedRolePoliciesRequest { RoleName = roleAllow }));
        Ensure(
            deniedMsg.Contains("is not authorized to perform: iam:ListAttachedRolePolicies", StringComparison.Ordinal),
            $"the denial must name the refused action iam:ListAttachedRolePolicies; got {Py.Repr(deniedMsg)}");
        Ensure(
            deniedMsg == ExpectedDenial(
                deniedMsg,
                $"User: {denyArn} is not authorized to perform: iam:ListAttachedRolePolicies on resource: role {roleAllow} with an explicit deny in an identity-based policy: {DenyAllArn}"),
            $"expected the exact AccessDenied message AWS returns, got {Py.Repr(deniedMsg)}");
        Ensure(
            denied == "AccessDenied",
            $"a session from a role carrying only {DenyAllArn} must be refused with exactly AccessDenied on the operation the other session just completed; got {Py.Repr(denied)}");

        // --- The allow session still works after the denial, so the difference is the role policy.
        var again = await Poll(
            () => ErrorCode(() => asAllow.ListAttachedRolePoliciesAsync(new ListAttachedRolePoliciesRequest { RoleName = roleAllow })),
            c => c == "UNEXPECTED_SUCCESS",
            BudgetS(ctx, 90.0),
            intervalS: 3,
            description: "the allow session still succeeds after the deny session's refusal");
        Ensure(again == "UNEXPECTED_SUCCESS", $"the allow session must still succeed after the deny session's refusal; got {Py.Repr(again)}");
    }

    /// <summary>
    /// `head` followed by the authorization-details pointer that ends `message`: the pointer's region and
    /// per-request authorization id are the only parts read back from it.
    /// </summary>
    private static string ExpectedDenial(string message, string head)
    {
        var found = Py.Search(AuthzTail + @"\Z", message ?? "");
        return head + (found.Success ? found.Value : ". Go to <authorization-details pointer>");
    }

    /// <summary>
    /// A poll's timeout, bounded by the runner's remaining time so the poll fails with its own message.
    /// </summary>
    private static double BudgetS(FidelityContext ctx, double capS)
    {
        double? left = ctx.TimeLeftSeconds;
        return Math.Max(1.0, Math.Min(capS, (left ?? capS) - 5.0));
    }

    /// <summary>
    /// The captured AWS error code, or a sentinel that cannot be mistaken for one on success.
    /// </summary>
    private static async Task<string> ErrorCode(Func<Task> fn)
    {
        try
        {
            await fn();
        }
        catch (AmazonServiceException exc)
        {
            return exc.ErrorCode;
        }

        return "UNEXPECTED_SUCCESS";
    }

    private static async Task<T> Poll<T, T2>(Func<Task<T>> probe, Func<T, bool> predicate, double timeoutS, double intervalS, T2 description)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        var last = await probe();

        while (!predicate(last))
        {
            if (FidelityTime.Monotonic() >= deadline)
            {
                throw Fail($"{Py.Str(description)} not reached within {timeoutS}s; last observation {Py.Repr(last)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            last = await probe();
        }

        return last;
    }

    private static string TrustAccountRoot(string accountId)
    {
        return Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{Py.Str(accountId)}:root" },
                ["Action"] = "sts:AssumeRole",
            }),
        });
    }

    /// <summary>
    /// AssumeRole against a just-created role transiently 403s until the trust policy propagates. IAM
    /// exposes no API that reports a trust policy as effective, so the wait is the bounded AccessDenied
    /// retry itself -- the one place a propagation wait is legitimate.
    /// </summary>
    private static async Task<Credentials> Assume(AmazonSecurityTokenServiceClient sts, string roleArn, string sessionName, double timeoutS = 90.0, double intervalS = 3.0)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        string? last = null;

        while (true)
        {
            try
            {
                return (await sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = sessionName })).Credentials;
            }
            catch (AmazonServiceException exc)
            {
                last = exc.ErrorCode;

                if (FidelityTime.Monotonic() >= deadline)
                {
                    throw new FidelityAssertionException($"could not assume {roleArn} within {timeoutS}s; last error {Py.Repr(last)}", exc);
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            }
        }
    }

    /// <summary>
    /// Error.Message of a call real AWS refuses; an unexpected SUCCESS raises.
    /// </summary>
    private static async Task<string> DenialMessage<T>(Func<Task<T>> fn)
    {
        T result = default!;
        try
        {
            result = await fn();
        }
        catch (AmazonServiceException exc)
        {
            return exc.Message ?? "";
        }

        throw Fail($"real AWS refuses this call, but it SUCCEEDED and returned {Py.Repr(result)}");
    }

    /// <summary>
    /// (code_or_OK, attached_policy_list_or_None) -- one probe, two observations.
    /// </summary>
    private static async Task<(string, List<AttachedPolicyType>?)> TryListAttached(AmazonIdentityManagementServiceClient client, string roleName)
    {
        try
        {
            return ("OK", ((await client.ListAttachedRolePoliciesAsync(new ListAttachedRolePoliciesRequest { RoleName = roleName })).AttachedPolicies ?? []));
        }
        catch (AmazonServiceException exc)
        {
            return (exc.ErrorCode, null);
        }
    }
}
