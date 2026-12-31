// Translated from behavioral/iam/check_iam_eval_deep_iam_1_denial_reason_messages_are_distinct.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.iam-eval-deep-iam-1-denial-reason-messages-are-distinct</summary>
[Category("AwsEvaluationSuite")]
public sealed class IamEvalDeepIam1DenialReasonMessagesAreDistinct
{
    private const string Check = "iam-eval-deep-iam-1-denial-reason-messages-are-distinct";

    private const string Policy = "sim2real-behav-denial-identity";
    private const string RolePolicy = "sim2real-behav-denial-role";
    private const string SessionName = "sim2real-denial-session";
    // Credential-propagation states: a fresh key or session is not yet known to every replica.
    private static readonly HashSet<string> Propagation = new() { "InvalidClientTokenId", "SignatureDoesNotMatch" };
    // Real AWS appends a per-request pointer to GetRequestAuthorizationDetails after the reason
    // clause. It carries a server-minted id, so it is matched by shape and never pinned.
    private static readonly Regex AuthzTail = new Regex(@"\. Go to https://\S+ for complete details, or call the GetRequestAuthorizationDetails API with the following authorization id: [A-Za-z0-9]+", RegexOptions.CultureInvariant);

    /// <summary>
    /// Four AccessDenied causes on iam:GetUser yield four distinct exact reason clauses: no allow,
    /// identity-policy deny, permissions-boundary deny (naming its ARN), and session-policy deny; each
    /// principal first passes a positive control. Reference:
    /// https://docs.aws.amazon.com/IAM/latest/UserGuide/troubleshoot_access-denied.html
    /// </summary>
    [Test]
    [DisplayName("iam.iam-eval-deep-iam-1-denial-reason-messages-are-distinct")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var account = (await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;

        string UserArn(string name)
        {
            return $"arn:aws:iam::{account}:user/{Py.Str(name)}";
        }

        // Targets: one per denial cause, plus a control target every principal may read.
        var targets = new Dictionary<string, string>();

        foreach (var label in new[] { "ctl", "none", "ident", "bound", "sess" })
        {
            var name = FidelityContext.UniqueName($"sim2real-behav-den-{label}-");
            await iam.CreateUserAsync(new CreateUserRequest { UserName = name, Tags = [new IamTag { Key = "sim2real", Value = Check }] });
            ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = name }));
            targets[label] = name;
        }

        // The boundary: allows everything except iam:GetUser on the boundary target.
        var boundaryArn = (await iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = FidelityContext.UniqueName("sim2real-behav-den-boundary-"),
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(
                    new JsonObject { ["Effect"] = "Allow", ["Action"] = "*", ["Resource"] = "*" },
                    new JsonObject { ["Effect"] = "Deny", ["Action"] = "iam:GetUser", ["Resource"] = UserArn(targets["bound"]) }),
            }),
            Description = "sim2real denial-reason boundary",
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Policy.Arn;
        ctx.OnCleanup(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = boundaryArn }));

        // The minted principal, bounded at creation so the boundary predates every grant.
        var user = FidelityContext.UniqueName("sim2real-behav-den-caller-");
        await iam.CreateUserAsync(new CreateUserRequest
        {
            UserName = user,
            PermissionsBoundary = boundaryArn,
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = user }));
        ctx.OnCleanup(() => iam.DeleteUserPermissionsBoundaryAsync(new DeleteUserPermissionsBoundaryRequest { UserName = user }));
        var stored = (await iam.GetUserAsync(new GetUserRequest { UserName = user })).User.PermissionsBoundary;
        Ensure(
            stored.PermissionsBoundaryArn == boundaryArn,
            $"the boundary must be attached before anything is concluded from it; got {Py.Repr(stored)}");

        var role = FidelityContext.UniqueName("sim2real-behav-den-role-");
        var roleArn = $"arn:aws:iam::{account}:role/{role}";
        // Allowed here: ctl, bound (the boundary then denies), ident (explicitly denied
        // below). NOT allowed anywhere: none.
        await iam.PutUserPolicyAsync(new PutUserPolicyRequest
        {
            UserName = user,
            PolicyName = Policy,
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(
                    new JsonObject
                    {
                        ["Effect"] = "Allow",
                        ["Action"] = "iam:GetUser",
                        ["Resource"] = ToJson(new[] { "ctl", "bound", "ident" }.Select(t => UserArn(targets[t])).ToList()),
                    },
                    new JsonObject { ["Effect"] = "Deny", ["Action"] = "iam:GetUser", ["Resource"] = UserArn(targets["ident"]) },
                    new JsonObject { ["Effect"] = "Allow", ["Action"] = "sts:AssumeRole", ["Resource"] = roleArn }),
            }),
        });
        ctx.OnCleanup(() => iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = user, PolicyName = Policy }));

        // Same-account trust delegated to identity policy: the account root as principal, so the
        // minted user's own sts:AssumeRole grant is what admits it.
        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = role,
            AssumeRolePolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{account}:root" },
                    ["Action"] = "sts:AssumeRole",
                }),
            }),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        });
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
                    ["Action"] = "iam:GetUser",
                    ["Resource"] = new JsonArray(UserArn(targets["ctl"]), UserArn(targets["sess"])),
                }),
            }),
        });
        ctx.OnCleanup(() => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = role, PolicyName = RolePolicy }));

        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = user })).AccessKey;
        ctx.OnCleanup(() => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = user, AccessKeyId = key.AccessKeyId }));
        var userCreds = new BasicAWSCredentials(key.AccessKeyId, key.SecretAccessKey);
        var asUser = ctx.IamClient(credentials: userCreds);

        // Positive control for the user: the grant on the control target is live.
        await StreakOk(
            () => Outcome(() => asUser.GetUserAsync(new GetUserRequest { UserName = targets["ctl"] })),
            description: "the minted user's iam:GetUser grant on the control target becomes effective");
        var ctlUser = await Outcome(() => asUser.GetUserAsync(new GetUserRequest { UserName = targets["ctl"] }));
        Ensure(ctlUser == ("OK", null), $"control GetUser as the minted user failed: {Py.Repr(ctlUser)}");

        var userArn = UserArn(user);
        var head = "User: {p} is not authorized to perform: iam:GetUser on resource: user {t} ";
        var observed = new Dictionary<string, string?>();

        string expectedMessage = "";
        string? reason = null;
        string? message = null;
        string code = "";
        foreach (var (label, expected) in new[]
        {
            ("none", "because no identity-based policy allows the iam:GetUser action"),
            ("ident", "with an explicit deny in an identity-based policy"),
            ("bound", $"with an explicit deny in a permissions boundary: {boundaryArn}"),
        })
        {
            (code, message) = await FirstSettled(
                () => Outcome(() => asUser.GetUserAsync(new GetUserRequest { UserName = targets[label] })),
                $"a denial of iam:GetUser on the {Py.Repr(label)} target");
            Ensure(
                code == "AccessDenied",
                $"GetUser on the {Py.Repr(label)} target must be refused with exactly AccessDenied; got {Py.Repr(code)}: {Py.Repr(message)}");
            reason = Reason(message, head.Replace("{p}", userArn, StringComparison.Ordinal).Replace("{t}", targets[label], StringComparison.Ordinal));
            Ensure(
                reason == expected,
                $"the {Py.Repr(label)} denial must carry the reason clause {Py.Repr(expected)}; got {Py.Repr(reason)} (full message {Py.Repr(message)})");
            expectedMessage = WithAuthorizationDetails(
                head.Replace("{p}", userArn, StringComparison.Ordinal).Replace("{t}", targets[label], StringComparison.Ordinal) + expected,
                message!);
            Ensure(message == expectedMessage, $"expected message {Py.Repr(expectedMessage)}, got {Py.Repr(message)}");
            observed[label] = reason;
        }

        // The session: the same minted user assumes the role with a session policy that allows
        // everything except iam:GetUser on the session target.
        var asUserSts = ctx.StsClient(credentials: userCreds);
        var sessionPolicy = Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(
                new JsonObject { ["Effect"] = "Allow", ["Action"] = "*", ["Resource"] = "*" },
                new JsonObject { ["Effect"] = "Deny", ["Action"] = "iam:GetUser", ["Resource"] = UserArn(targets["sess"]) }),
        });
        List<AssumeRoleResponse> assumedBox = [];

        async Task Assume()
        {
            assumedBox.Add(await asUserSts.AssumeRoleAsync(new AssumeRoleRequest
            {
                RoleArn = roleArn,
                RoleSessionName = SessionName,
                Policy = sessionPolicy,
                DurationSeconds = 900,
            }));
        }

        var assumed = await Poll(
            () => Outcome(Assume),
            o => o.Item1 == "OK",
            timeoutS: 120,
            intervalS: 3,
            description: "the minted user may assume the role (identity grant + new role propagate)");
        Ensure(assumed == ("OK", null) && assumedBox.Count > 0, $"AssumeRole as the minted user failed: {Py.Repr(assumed)}");
        var last = assumedBox[^1];
        var sess = last.Credentials;
        var asSession = ctx.IamClient(credentials: sess);
        var sessionArn = last.AssumedRoleUser.Arn;
        Ensure(sessionArn == $"arn:aws:sts::{account}:assumed-role/{role}/{SessionName}", $"unexpected assumed-role ARN {Py.Repr(sessionArn)}");

        await StreakOk(
            () => Outcome(() => asSession.GetUserAsync(new GetUserRequest { UserName = targets["ctl"] })),
            description: "the role session's iam:GetUser grant on the control target is effective");
        var ctlSess = await Outcome(() => asSession.GetUserAsync(new GetUserRequest { UserName = targets["ctl"] }));
        Ensure(
            ctlSess == ("OK", null),
            $"control GetUser as the role session failed \u2014 the session policy must narrow, not revoke: {Py.Repr(ctlSess)}");
        (code, message) = await FirstSettled(
            () => Outcome(() => asSession.GetUserAsync(new GetUserRequest { UserName = targets["sess"] })),
            description: "a session-policy denial of iam:GetUser on the session target");
        Ensure(
            code == "AccessDenied",
            $"GetUser on the session target must be refused with exactly AccessDenied; got {Py.Repr(code)}: {Py.Repr(message)}");
        reason = Reason(message, head.Replace("{p}", sessionArn, StringComparison.Ordinal).Replace("{t}", targets["sess"], StringComparison.Ordinal));
        Ensure(
            reason == "with an explicit deny in a session policy",
            $"the session denial must carry 'with an explicit deny in a session policy'; got {Py.Repr(reason)} (full message {Py.Repr(message)})");
        expectedMessage = WithAuthorizationDetails(
            head.Replace("{p}", sessionArn, StringComparison.Ordinal).Replace("{t}", targets["sess"], StringComparison.Ordinal) + reason,
            message!);
        Ensure(message == expectedMessage, $"expected message {Py.Repr(expectedMessage)}, got {Py.Repr(message)}");
        observed["sess"] = reason;

        // The four reason clauses are pairwise distinct: no cause is reported as another.
        var clauses = observed.Values.ToList();
        Ensure(clauses.Count == 4 && clauses.ToHashSet().Count == 4, $"the four denial reasons must be pairwise distinct; got {Py.Repr(observed)}");
    }

    /// <summary>
    /// ("OK", None) on success, else (error code, error message). Only credential-propagation codes are
    /// retried (bounded): a fresh key flickers InvalidClientTokenId across IAM replicas. Every other code
    /// is returned on first sight.
    /// </summary>
    private static async Task<(string, string?)> Outcome(Func<Task> fn, int settleS = 60)
    {
        var deadline = FidelityTime.Monotonic() + settleS;

        while (true)
        {
            try
            {
                await fn();
            }
            catch (AmazonServiceException exc)
            {
                var err = exc;

                if (Propagation.Contains(err.ErrorCode) && FidelityTime.Monotonic() < deadline)
                {
                    await FidelityTime.Delay(TimeSpan.FromSeconds(2));
                    continue;
                }

                return (err.ErrorCode, err.Message);
            }

            return ("OK", null);
        }
    }

    private static async Task<T> Poll<T>(Func<Task<T>> probe, Func<T, bool> predicate, double timeoutS, double intervalS, string description)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        var last = await probe();

        while (!predicate(last))
        {
            if (FidelityTime.Monotonic() >= deadline)
            {
                throw Fail($"{description} not reached within {timeoutS}s; last observation {Py.Repr(last)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            last = await probe();
        }

        return last;
    }

    /// <summary>
    /// Poll until `call` (an _outcome thunk) succeeds `n` times IN A ROW. Measured on real IAM: a first
    /// success can be followed by a stale replica refusing the same grant, so one success is not a
    /// propagation barrier.
    /// </summary>
    private static async Task<int> StreakOk(Func<Task<(string, string?)>> call, string description, int n = 3, double timeoutS = 120)
    {
        var run = new Dictionary<string, int> { ["n"] = 0 };

        async Task<int> Step()
        {
            run["n"] = await call() == ("OK", null) ? run["n"] + 1 : 0;
            return run["n"];
        }

        return await Poll(Step, k => k >= n, timeoutS, intervalS: 2, description: description);
    }

    /// <summary>
    /// First observation that is neither a credential-propagation state nor a success. A success means the
    /// deny has not reached this replica yet, so it is polled through (bounded).
    /// </summary>
    private static async Task<(string, string?)> FirstSettled(Func<Task<(string, string?)>> probe, string description)
    {
        return await Poll(probe, o => !Propagation.Contains(o.Item1) && o.Item1 != "OK", timeoutS: 60, intervalS: 3, description: description);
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
        return $"{baseValue}. Go to https://{region}.console.aws.amazon.com/iam/home?region={region}#/authorization-details/{authId} for complete details, or call the GetRequestAuthorizationDetails API with the following authorization id: {authId}";
    }

    /// <summary>
    /// Split an AccessDenied message into the reason clause after `head`, dropping the tail.
    /// </summary>
    private static string? Reason(string? message, string head)
    {
        Ensure(message!.StartsWith(head, StringComparison.Ordinal), $"AccessDenied message must start with {Py.Repr(head)}; got {Py.Repr(message)}");
        var rest = message![head.Length..];
        var m = Py.Search(AuthzTail, rest);

        if (m.Success)
        {
            Ensure(m.Index + m.Length == rest.Length, $"text follows the authorization-details pointer in {Py.Repr(message)}");
            rest = Py.Head(rest, m.Index);
        }

        return rest;
    }
}
