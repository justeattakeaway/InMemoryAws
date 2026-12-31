// Translated from behavioral/sts/check_assume_role_session_policy_action_wildcard_granularity.py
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

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.assume-role-session-policy-action-wildcard-granularity</summary>
[Category("AwsEvaluationSuite")]
public sealed class AssumeRoleSessionPolicyActionWildcardGranularity
{
    // What an error-code helper returns when the call succeeds: equal to no AWS error code.
    private const string Ok = "(no error: the call succeeded)";

    // IAM ends a denial with a pointer to a per-request authorization id, given twice (in a console URL
    // and on its own); every other character is graded.
    private const string AuthzTail = "\\. Go to https://[a-z0-9-]+\\.console\\.aws\\.amazon\\.com/iam/home\\?region=[a-z0-9-]+#/authorization-details/(\\w+) for complete details, or call the GetRequestAuthorizationDetails API with the following authorization id: \\1";

    /// <summary>
    /// A session policy's Action is matched at exactly the granularity written: iam:ListRoles grants only
    /// itself, iam:ListR* only the matching prefix, and iam:List* both; a too-generous or too-strict
    /// matcher is caught on the real request path.
    /// </summary>
    [Test]
    [DisplayName("sts.assume-role-session-policy-action-wildcard-granularity")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);

        var sts = ctx.Sts;

        async Task<string> ErrorCode(Func<Task> fn)
        {
            try
            {
                await fn();
            }
            catch (AmazonServiceException exc)
            {
                return exc.ErrorCode;
            }

            return Ok;
        }

        // Bounded poll to a condition. Raises on deadline miss -- never a bare sleep.
        async Task<T> Poll<T>(Func<Task<T>> probe, Func<T, bool> predicate, double timeoutS, double intervalS = 3.0, string description = "condition")
        {
            var deadline = FidelityTime.Monotonic() + timeoutS;

            while (true)
            {
                var last = await probe();

                if (predicate(last))
                {
                    return last;
                }

                if (FidelityTime.Monotonic() >= deadline)
                {
                    throw Fail($"{description} not reached within {timeoutS}s (last observed: {Py.Repr(last)})");
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            }
        }

        // Codes that mean "this freshly minted credential is not globally active yet", NOT a policy
        // decision. Polling past them is what keeps the policy assertions honest.
        // Poll until fn() succeeds. Used for POSITIVE controls, where a transient InvalidClientTokenId or an
        // unpropagated identity policy must not be read as a denial.
        async Task<string> PollAllowed<T>(Func<Task<T>> fn, double timeoutS = 120.0, string what = "call")
        {
            return await Poll(() => ErrorCode(fn), c => c == Ok, timeoutS, intervalS: 3.0, description: $"{what} became permitted");
        }

        // Poll until fn() fails with exactly `expected`, returning (code, message); called only after a positive control
        // proved the credential live and the policy propagated.
        async Task<(string, string)> PollDenied(Func<Task> fn, string expected, double timeoutS = 60.0, string what = "call")
        {
            var seen = new Dictionary<string, string>();

            async Task<string> Probe()
            {
                try
                {
                    await fn();
                }
                catch (AmazonServiceException exc)
                {
                    seen["message"] = exc.Message;
                    return exc.ErrorCode;
                }

                return Ok;
            }

            var code = await Poll(Probe, c => c == expected, timeoutS, intervalS: 3.0, description: $"{what} became refused with {expected}");
            return (code, seen.GetValueOrDefault("message", ""));
        }

        async Task WaitCredsActive(Credentials creds)
        {
            // GetCallerIdentity requires no permissions at all, so it is the one safe liveness
            // probe for a session whose permissions are deliberately narrow.
            var probe = ctx.StsClient(credentials: creds);
            await Poll(
                () => ErrorCode(() => probe.GetCallerIdentityAsync(new GetCallerIdentityRequest())),
                c => c == Ok,
                timeoutS: 120.0,
                intervalS: 2.0,
                description: "temporary credentials became active");
        }

        GetCallerIdentityResponse? identityCache = null;

        async Task<GetCallerIdentityResponse?> Identity()
        {
            if (identityCache is null)
            {
                identityCache = await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest());
            }

            return identityCache;
        }

        async Task<string> AccountId()
        {
            return (await Identity())!.Account;
        }

        List<IamTag> TagsKv()
        {
            return [new IamTag { Key = "sim2real:managed", Value = "true" }, new IamTag { Key = "sim2real:prefix", Value = "sim2real-behav" }];
        }

        async Task<JsonNode?> TrustRoot(object? condition = null, List<string>? actions = null)
        {
            JsonNode? stmt = new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{await AccountId()}:root" },
                ["Action"] = actions is not null ? ToJson(actions) : new JsonArray((JsonNode?)"sts:AssumeRole"),
            };

            if (condition is not null)
            {
                stmt!["Condition"] = ToJson(condition);
            }

            return new JsonObject { ["Version"] = "2012-10-17", ["Statement"] = new JsonArray((JsonNode?)stmt?.DeepClone()) };
        }

        JsonNode? Allow(JsonNode? actions, string resource = "*", JsonNode? condition = null)
        {
            JsonNode? stmt = new JsonObject { ["Effect"] = "Allow", ["Action"] = actions?.DeepClone(), ["Resource"] = resource };

            if (condition is not null)
            {
                stmt!["Condition"] = condition?.DeepClone();
            }

            return new JsonObject { ["Version"] = "2012-10-17", ["Statement"] = new JsonArray((JsonNode?)stmt?.DeepClone()) };
        }

        async Task DropRole(AmazonIdentityManagementServiceClient iam, string roleName)
        {
            // Attached managed policies and inline policies both block delete_role.
            await foreach (var page in iam.Paginators.ListAttachedRolePolicies(new ListAttachedRolePoliciesRequest { RoleName = roleName }).Responses)
            {
                foreach (var pol in (page.AttachedPolicies ?? []))
                {
                    await iam.DetachRolePolicyAsync(new DetachRolePolicyRequest { RoleName = roleName, PolicyArn = pol.PolicyArn });
                }
            }

            await foreach (var page in iam.Paginators.ListRolePolicies(new ListRolePoliciesRequest { RoleName = roleName }).Responses)
            {
                foreach (var pname in (page.PolicyNames ?? []))
                {
                    await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = roleName, PolicyName = pname });
                }
            }

            await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName });
            await Poll(
                () => ErrorCode(() => iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName })),
                c => c == "NoSuchEntity",
                timeoutS: 60.0,
                intervalS: 2.0,
                description: $"role {roleName} disappeared");
        }

        // Create a role with teardown registered at creation; return (name, arn, id).
        async Task<(string, string, string)> CreateRole(AmazonIdentityManagementServiceClient iam, JsonNode? trustPolicy, JsonNode? inlinePolicy = null, int maxSessionDuration = 3600)
        {
            var roleName = FidelityContext.UniqueName("sim2real-behav-sts-role-");
            var created = (await iam.CreateRoleAsync(new CreateRoleRequest
            {
                RoleName = roleName,
                AssumeRolePolicyDocument = Dumps(trustPolicy),
                MaxSessionDuration = maxSessionDuration,
                Tags = TagsKv(),
            })).Role;
            ctx.OnCleanup(() => DropRole(iam, roleName));

            if (inlinePolicy is not null)
            {
                await iam.PutRolePolicyAsync(new PutRolePolicyRequest
                {
                    RoleName = roleName,
                    PolicyName = "sim2real-behav-inline",
                    PolicyDocument = Dumps(inlinePolicy),
                });
            }

            return (roleName, created.Arn, created.RoleId);
        }

        // Returns the AssumeRole response dict on success, or the error CODE string on failure -- so `result ==
        // "AccessDenied"` simultaneously proves the specific code AND that no credentials were issued.
        async Task<object?> TryAssume(AmazonSecurityTokenServiceClient client, string roleArn, string sessionName, AssumeRoleRequest kw)
        {
            try
            {
                return await client.AssumeRoleAsync(
                    With(kw, r =>
                    {
                        r.RoleArn = roleArn;
                        r.RoleSessionName = sessionName;
                    }));
            }
            catch (AmazonServiceException exc)
            {
                return exc.ErrorCode;
            }
        }

        async Task<object?> WaitAssumable(AmazonSecurityTokenServiceClient client, string roleArn, string sessionName, AssumeRoleRequest kw)
        {
            // Trust-policy propagation lags seconds after create/update; a negative asserted before
            // this positive control could pass only because propagation had not completed.
            return await Poll(
                () => TryAssume(client, roleArn, sessionName, kw),
                r => r is AssumeRoleResponse,
                timeoutS: 180.0,
                intervalS: 3.0,
                description: $"role {roleArn} became assumable");
        }

        string Sess()
        {
            return FidelityContext.UniqueName("sim2real-behav-sess-");
        }

        var iam = ctx.Iam;

        var (roleName, roleArn, roleId) = await CreateRole(iam, await TrustRoot(), Allow(new JsonArray((JsonNode?)"iam:List*")));

        async Task<(AmazonIdentityManagementServiceClient, string)> Scoped(List<string> actions)
        {
            var resp = await Poll(
                () => TryAssume(sts, roleArn, Sess(), new AssumeRoleRequest { Policy = Dumps(Allow(ToJson(actions))) }),
                r => r is AssumeRoleResponse,
                timeoutS: 180.0,
                intervalS: 3.0,
                description: $"AssumeRole with session policy Action={Py.Repr(actions)} succeeded");
            await WaitCredsActive(((AssumeRoleResponse)resp!).Credentials);
            return (ctx.IamClient(credentials: ((AssumeRoleResponse)resp!).Credentials), ((AssumeRoleResponse)resp!).AssumedRoleUser.Arn);
        }

        // --- POSITIVE CONTROL: no session policy. The role's iam:List* grant covers both calls, so
        // both must succeed; anything denied below is therefore the session policy's doing.
        var baseValue = await WaitAssumable(sts, roleArn, Sess(), new AssumeRoleRequest());
        await WaitCredsActive(((AssumeRoleResponse)baseValue!).Credentials);
        var baseIam = ctx.IamClient(credentials: ((AssumeRoleResponse)baseValue!).Credentials);
        await PollAllowed(() => baseIam.ListRolesAsync(new ListRolesRequest()), what: "unscoped session iam:ListRoles");
        await PollAllowed(() => baseIam.ListUsersAsync(new ListUsersRequest()), what: "unscoped session iam:ListUsers");

        // (a) exact action: must not be matched as a prefix.
        var (exact, exactArn) = await Scoped(["iam:ListRoles"]);
        await PollAllowed(() => exact.ListRolesAsync(new ListRolesRequest()), what: "Action='iam:ListRoles' -> iam:ListRoles");
        var (codeExact, messageExact) = await PollDenied(
            () => exact.ListUsersAsync(new ListUsersRequest()),
            "AccessDenied",
            what: "Action='iam:ListRoles' -> iam:ListUsers");
        Ensure(
            codeExact == "AccessDenied",
            $"an exact Action must not be matched as a prefix: a session policy granting only iam:ListRoles allowed iam:ListUsers (got {Py.Repr(codeExact)})");
        Ensure(
            messageExact == ExpectedDenial(
                messageExact,
                $"User: {exactArn} is not authorized to perform: iam:ListUsers on resource: arn:aws:iam::{await AccountId()}:user/ because no session policy allows the iam:ListUsers action"),
            messageExact);

        // (b) prefix wildcard: must not be widened to the whole service.
        var (prefix, prefixArn) = await Scoped(["iam:ListR*"]);
        await PollAllowed(() => prefix.ListRolesAsync(new ListRolesRequest()), what: "Action='iam:ListR*' -> iam:ListRoles");
        var (codePrefix, messagePrefix) = await PollDenied(
            () => prefix.ListUsersAsync(new ListUsersRequest()),
            "AccessDenied",
            what: "Action='iam:ListR*' -> iam:ListUsers");
        Ensure(
            codePrefix == "AccessDenied",
            $"a prefix wildcard must not be widened to the service: a session policy granting only iam:ListR* allowed iam:ListUsers (got {Py.Repr(codePrefix)})");
        Ensure(
            messagePrefix == ExpectedDenial(
                messagePrefix,
                $"User: {prefixArn} is not authorized to perform: iam:ListUsers on resource: arn:aws:iam::{await AccountId()}:user/ because no session policy allows the iam:ListUsers action"),
            messagePrefix);

        // (c) proves the matcher does not just deny every wildcard, which would pass (a) and (b).
        var (broad, broadArn) = await Scoped(["iam:List*"]);
        await PollAllowed(() => broad.ListRolesAsync(new ListRolesRequest()), what: "Action='iam:List*' -> iam:ListRoles");
        await PollAllowed(() => broad.ListUsersAsync(new ListUsersRequest()), what: "Action='iam:List*' -> iam:ListUsers");

        await PollAllowed(() => baseIam.ListUsersAsync(new ListUsersRequest()), what: $"unscoped control session on {roleName} (still)");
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
}
