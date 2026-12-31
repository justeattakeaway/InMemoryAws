// Translated from behavioral/iam/check_op_contract_list_users_live_enforcement_denied.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-list-users-live-enforcement-denied</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractListUsersLiveEnforcementDenied
{
    private const string Check = "op-contract-list-users-live-enforcement-denied";

    // IAM ends a denial with a pointer to a per-request authorization id, given twice (in a console URL
    // and on its own); every other character is graded.
    private const string AuthzTail = "\\. Go to https://[a-z0-9-]+\\.console\\.aws\\.amazon\\.com/iam/home\\?region=[a-z0-9-]+#/authorization-details/(\\w+) for complete details, or call the GetRequestAuthorizationDetails API with the following authorization id: \\1";

    /// <summary>
    /// ListUsers with a PathPrefix reports the created user; a role session's real signed ListUsers fails
    /// with AccessDenied and the exact message once an explicit Deny is attached and succeeds again once it
    /// is removed, while the check's own caller keeps listing users.
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-list-users-live-enforcement-denied")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;

        var path = $"/{FidelityContext.UniqueName("sim2real-lu")}/";
        var name = FidelityContext.UniqueName("sim2real-user-");
        var arn = (await iam.CreateUserAsync(new CreateUserRequest
        {
            UserName = name,
            Path = path,
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).User.Arn;
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = name }));

        var resp = await iam.ListUsersAsync(new ListUsersRequest { PathPrefix = path });
        List<User> matches = (resp.Users ?? []).Where(u => u.UserName == name).ToList();
        Ensure(matches.Count == 1, Py.Repr((resp.Users ?? [])));
        Ensure(matches[0].Arn == arn, "matches[0]['Arn'] == arn");

        var (asRole, iamAsRole, sessionArn) = await AssumeAllowAllRole(ctx);

        // --- Positive control, captured BEFORE anything is broken: with only the broad Allow in
        // place, the real signed ListUsers must succeed for this exact principal and wiring.
        var (beforeCode, _) = await PollForCode(() => asRole.ListUsersAsync(new ListUsersRequest { PathPrefix = path }));
        Ensure(
            beforeCode is null,
            $"with only the Allow in place, the assumed role's real signed ListUsers must succeed; got error code {Py.Repr(beforeCode)}");

        // --- Break exactly ONE thing: an inline Deny naming iam:ListUsers and nothing else.
        var denyPolicy = "deny-list-users";
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = iamAsRole,
            PolicyName = denyPolicy,
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Deny", ["Action"] = "iam:ListUsers", ["Resource"] = "*" }),
            }),
        });
        ctx.OnCleanup(() => DropDeny(iam, iamAsRole, denyPolicy));

        var (deniedCode, deniedMessage) = await PollForCode(
            () => asRole.ListUsersAsync(new ListUsersRequest { PathPrefix = path }),
            want: "AccessDenied");
        Ensure(deniedCode == "AccessDenied", $"expected AccessDenied, got {Py.Repr(deniedCode)}");
        var accountId = arn.Split(":").ToList()[4];
        var expected = ExpectedDenial(
            deniedMessage!,
            $"User: {sessionArn} is not authorized to perform: iam:ListUsers on resource: arn:aws:iam::{accountId}:user{path} with an explicit deny in an identity-based policy");
        Ensure(deniedMessage == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(deniedMessage)}");

        // positive control: the original principal's access is unaffected by a Deny scoped to the
        // other role
        var resp2 = await iam.ListUsersAsync(new ListUsersRequest { PathPrefix = path });
        Ensure((resp2.Users ?? []).Any(u => u.UserName == name), "any((u['UserName'] == name for u in resp2['Users']))");

        // --- Reverse the one change: the effect must be reversible, so the denial was caused by
        // the Deny and not by drift.
        await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = iamAsRole, PolicyName = denyPolicy });
        var (restoredCode, _) = await PollForCode(() => asRole.ListUsersAsync(new ListUsersRequest { PathPrefix = path }));
        Ensure(
            restoredCode is null,
            $"deleting the Deny must restore the assumed role's real signed ListUsers; got error code {Py.Repr(restoredCode)}");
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
    /// Create a role trusted by this account, grant it a broad Allow, assume it, and return
    /// (client-as-role, role_name, assumed-role session ARN) — the client comes from ctx.client, so it is
    /// pinned to the same endpoint ctx uses and the emulator arm exercises the emulator's own authorizer
    /// rather than falling through to real AWS.
    /// </summary>
    private static async Task<(AmazonIdentityManagementServiceClient, string, string)> AssumeAllowAllRole(FidelityContext ctx)
    {
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var accountId = (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;
        var roleName = FidelityContext.UniqueName("sim2real-deny-role-");
        JsonNode? trustDoc = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{accountId}:root" },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        var roleArn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = Dumps(trustDoc),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role.Arn;
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }));

        JsonNode? allowDoc = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "*", ["Resource"] = "*" }),
        };
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = roleName, PolicyName = "allow-all", PolicyDocument = Dumps(allowDoc) });
        ctx.OnCleanup(() => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = roleName, PolicyName = "allow-all" }));

        var deadline = FidelityTime.Monotonic() + 90.0;
        Credentials? creds = null;
        AmazonServiceException? lastErr = null;

        string sessionArn = "";
        while (FidelityTime.Monotonic() < deadline && creds is null)
        {
            try
            {
                var resp = await sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = "sim2real-deny-test" });
                creds = resp.Credentials;
                sessionArn = resp.AssumedRoleUser.Arn;
            }
            catch (AmazonServiceException exc)
            {
                lastErr = exc;
                await FidelityTime.Delay(TimeSpan.FromSeconds(2.0));
            }
        }

        if (creds is null)
        {
            throw Fail($"could not assume deny-role within timeout: {lastErr?.Message}");
        }

        var asRole = ctx.IamClient(credentials: creds!);
        return (asRole, roleName, sessionArn);
    }

    /// <summary>
    /// Teardown-only: the body deletes this policy itself, so tolerate it already being gone.
    /// </summary>
    private static async Task DropDeny(AmazonIdentityManagementServiceClient iam, string roleName, string policyName)
    {
        try
        {
            await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = roleName, PolicyName = policyName });
        }
        catch (AmazonServiceException exc)
        {
            if (exc.ErrorCode != "NoSuchEntity")
            {
                throw;
            }
        }
    }

    /// <summary>
    /// Poll for a call to settle into the wanted state: `want=None` means "succeeds with no error",
    /// `want="SomeCode"` means that error code specifically. Returns (code, message); raises on timeout
    /// rather than returning a value the caller could mistake for success.
    /// </summary>
    private static async Task<(string?, string?)> PollForCode(Func<Task> fn, string? want = null, double timeoutS = 90.0, double intervalS = 3.0)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        var last = "UNEXPECTED_SUCCESS";

        while (FidelityTime.Monotonic() < deadline)
        {
            string? message = null;

            try
            {
                await fn();
                last = null;
            }
            catch (AmazonServiceException exc)
            {
                last = exc.ErrorCode;
                message = exc.Message;
            }

            if (last == want)
            {
                return (last, message);
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
        }

        throw Fail($"did not converge on {Py.Repr(want)} within {timeoutS}s; last observed {Py.Repr(last)}");
    }
}
