// Translated from behavioral/iam/check_session_policy_intersects_the_role_policy.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.session-policy-intersects-the-role-policy</summary>
[Category("AwsEvaluationSuite")]
public sealed class SessionPolicyIntersectsTheRolePolicy
{
    private const string Check = "session-policy-intersects-the-role-policy";

    private const string RolePolicy = "sim2real-behav-sess-role-grant";

    /// <summary>
    /// A session policy passed to sts:AssumeRole intersects the role policy: an action both allow succeeds,
    /// while an action only the role allows and one only the session policy grants each fail with
    /// AccessDenied and the exact message.
    /// </summary>
    [Test]
    [DisplayName("iam.session-policy-intersects-the-role-policy")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var identity = await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest());
        var accountId = identity.Account;

        var role = FidelityContext.UniqueName("sim2real-behav-sess-role-");
        var roleArn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = role,
            Path = "/",
            AssumeRolePolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{accountId}:root" },
                    ["Action"] = "sts:AssumeRole",
                }),
            }),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role.Arn;
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role }));

        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = role,
            PolicyName = RolePolicy,
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Action"] = new JsonArray("iam:GetRole", "iam:ListAttachedRolePolicies"),
                    ["Resource"] = roleArn,
                }),
            }),
        });
        ctx.OnCleanup(() => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = role, PolicyName = RolePolicy }));

        // --- Baseline, with NO session policy: the role policy alone grants both. This is the positive
        // control for everything below, and sessions need no cleanup -- they expire on their own.
        // The role's permission policy replicates per-replica after AssumeRole already succeeded on
        // the trust policy, and IAM reports neither as effective, so each leg expecting a fresh grant
        // to work is a bounded poll on that success and raises on non-convergence.
        var baseline = ctx.IamClient(
            credentials: (await Assume(sts, identity.Arn, roleArn, "sim2real-behav-sess-base", timeoutS: BudgetS(ctx, 90.0))));
        var baseGet = await Poll(
            () => ErrorCode(() => baseline.GetRoleAsync(new GetRoleRequest { RoleName = role })),
            c => c == "UNEXPECTED_SUCCESS",
            BudgetS(ctx, 90.0),
            intervalS: 3,
            description: "the role policy becomes effective for iam:GetRole on the baseline session");
        Ensure(
            baseGet == "UNEXPECTED_SUCCESS",
            $"the role policy grants iam:GetRole, so the unrestricted session must succeed; got {Py.Repr(baseGet)}");
        var baseList = await Poll(
            () => ErrorCode(() => baseline.ListAttachedRolePoliciesAsync(new ListAttachedRolePoliciesRequest { RoleName = role })),
            c => c == "UNEXPECTED_SUCCESS",
            BudgetS(ctx, 90.0),
            intervalS: 3,
            description: "the role policy becomes effective for iam:ListAttachedRolePolicies");
        Ensure(
            baseList == "UNEXPECTED_SUCCESS",
            $"the role policy grants iam:ListAttachedRolePolicies, so the unrestricted session must succeed; got {Py.Repr(baseList)}");

        // --- Break exactly one thing: a session policy that narrows to iam:GetRole only.
        var narrowed = ctx.IamClient(
            credentials: (await Assume(
                sts,
                identity.Arn,
                roleArn,
                "sim2real-behav-sess-narrow",
                SessionPolicy("iam:GetRole", roleArn),
                BudgetS(ctx, 90.0))));
        var narrowGet = await Poll(
            () => ErrorCode(() => narrowed.GetRoleAsync(new GetRoleRequest { RoleName = role })),
            c => c == "UNEXPECTED_SUCCESS",
            BudgetS(ctx, 90.0),
            intervalS: 3,
            description: "the narrowed session keeps the action inside the intersection");
        Ensure(
            narrowGet == "UNEXPECTED_SUCCESS",
            $"iam:GetRole is inside the intersection of both documents, so the narrowed session must still succeed; got {Py.Repr(narrowGet)}");
        var narrowList = await ErrorCode(() => narrowed.ListAttachedRolePoliciesAsync(new ListAttachedRolePoliciesRequest { RoleName = role }));
        Ensure(
            narrowList == "AccessDenied",
            $"iam:ListAttachedRolePolicies is allowed by the role policy but absent from the session policy, so it must be refused with exactly AccessDenied; got {Py.Repr(narrowList)} -- an emulator that ignores the Policy parameter over-permits here");
        var narrowMsg = await DenialMessage(() => narrowed.ListAttachedRolePoliciesAsync(new ListAttachedRolePoliciesRequest { RoleName = role }));
        var narrowArn = $"arn:aws:sts::{accountId}:assumed-role/{role}/sim2real-behav-sess-narrow";
        var expectedMsg = WithAuthorizationDetails(
            $"User: {narrowArn} is not authorized to perform: iam:ListAttachedRolePolicies on resource: role {role} because no session policy allows the iam:ListAttachedRolePolicies action",
            narrowMsg);
        Ensure(narrowMsg == expectedMsg, $"expected message {Py.Repr(expectedMsg)}, got {Py.Repr(narrowMsg)}");

        // --- A session policy grants NOTHING on its own: the same claim from the other direction.
        var granting = ctx.IamClient(
            credentials: (await Assume(
                sts,
                identity.Arn,
                roleArn,
                "sim2real-behav-sess-grant",
                SessionPolicy("iam:CreateUser", "*"),
                BudgetS(ctx, 90.0))));
        var probeUser = FidelityContext.UniqueName("sim2real-behav-sess-probe-");
        string? created = null;

        string grantMsg = "";
        string grantCode = "";
        var succeeded1 = false;
        try
        {
            await granting.CreateUserAsync(new CreateUserRequest { UserName = probeUser, Path = "/" });
            succeeded1 = true;
        }
        catch (AmazonServiceException exc)
        {
            grantCode = exc.ErrorCode;
            grantMsg = exc.Message ?? "";
        }

        if (succeeded1)
        {
            // If the service wrongly ACCEPTED this, the user now exists; register its cleanup before the
            // assertion below aborts the check.
            created = probeUser;
            grantCode = "UNEXPECTED_SUCCESS";
            grantMsg = "";
        }

        if (created is not null)
        {
            ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = created }));
        }

        Ensure(
            grantCode == "AccessDenied",
            $"the role policy does not grant iam:CreateUser, so a session policy granting it must confer nothing and the call must be refused with exactly AccessDenied; got {Py.Repr(grantCode)} -- the combination is an intersection, not a union");
        var grantArn = $"arn:aws:sts::{accountId}:assumed-role/{role}/sim2real-behav-sess-grant";
        var expectedGrantMsg = WithAuthorizationDetails(
            $"User: {grantArn} is not authorized to perform: iam:CreateUser on resource: arn:aws:iam::{accountId}:user/{probeUser} because no identity-based policy allows the iam:CreateUser action",
            grantMsg);
        Ensure(grantMsg == expectedGrantMsg, $"expected message {Py.Repr(expectedGrantMsg)}, got {Py.Repr(grantMsg)}");

        // --- The baseline session still works at the end, so none of the above is drift.
        var still = await Poll(
            () => ErrorCode(() => baseline.ListAttachedRolePoliciesAsync(new ListAttachedRolePoliciesRequest { RoleName = role })),
            c => c == "UNEXPECTED_SUCCESS",
            BudgetS(ctx, 90.0),
            intervalS: 3,
            description: "the unrestricted session still succeeds at the end of the check");
        Ensure(
            still == "UNEXPECTED_SUCCESS",
            $"the unrestricted session must still succeed at both actions at the end of the check; iam:ListAttachedRolePolicies returned {Py.Repr(still)}");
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

    /// <summary>
    /// IAM's access-denied text: `base` followed by a pointer to the per-request authorization id, the one
    /// opaque token read back from the message; the console link names us-east-1.
    /// </summary>
    private static string WithAuthorizationDetails(string baseValue, string message)
    {
        var region = "us-east-1";
        var marker = "authorization id: ";
        var authId = !string.IsNullOrEmpty(message) && message.Contains(marker, StringComparison.Ordinal) ? Py.RSplit(message, marker, 1)[^1] : "<absent>";
        return $"{Py.Str(baseValue)}. Go to https://{region}.console.aws.amazon.com/iam/home?region={region}#/authorization-details/{authId} for complete details, or call the GetRequestAuthorizationDetails API with the following authorization id: {authId}";
    }

    /// <summary>
    /// AssumeRole with the bounded AccessDenied retry a just-written trust policy needs. A
    /// MalformedPolicyDocument on the session-policy parameter is re-raised immediately rather than
    /// retried: an emulator that rejects the parameter outright is a fidelity gap, not a transient.
    /// </summary>
    private static async Task<Credentials> Assume(AmazonSecurityTokenServiceClient sts, string callerArn, string roleArn, string sessionName, string? policy = null, double timeoutS = 90.0, double intervalS = 3.0)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        // The denial AWS answers while the just-written trust policy has not reached every replica.
        var denial = $"User: {Py.Str(callerArn)} is not authorized to perform: sts:AssumeRole on resource: {roleArn}";
        var kw = new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = sessionName };

        if (policy is not null)
        {
            kw.Policy = policy;
        }

        string? last = null;

        while (true)
        {
            try
            {
                return (await sts.AssumeRoleAsync(kw)).Credentials;
            }
            catch (AmazonServiceException exc)
            {
                last = exc.ErrorCode;
                var message = exc.Message ?? "";
                var propagating = last == "AccessDenied" && new[] { denial, WithAuthorizationDetails(denial, message) }.Contains(message);

                if (!propagating || FidelityTime.Monotonic() >= deadline)
                {
                    throw new FidelityAssertionException(
                        $"AssumeRole on {Py.Repr(roleArn)} (session policy: {Py.Repr(policy is not null)}) failed with {Py.Repr(last)}: {Py.Repr(message)}",
                        exc);
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            }
        }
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

    private static string SessionPolicy(JsonNode? action, JsonNode? resource)
    {
        return Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = action?.DeepClone(),
                ["Resource"] = resource?.DeepClone(),
            }),
        });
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
}
