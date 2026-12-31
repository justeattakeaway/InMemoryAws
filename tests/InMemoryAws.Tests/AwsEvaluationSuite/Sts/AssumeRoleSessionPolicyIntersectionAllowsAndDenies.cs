// Translated from behavioral/sts/check_assume_role_session_policy_intersection_allows_and_denies.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.S3.Model;
using Amazon.SecurityToken;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.assume-role-session-policy-intersection-allows-and-denies</summary>
[Category("AwsEvaluationSuite")]
public sealed class AssumeRoleSessionPolicyIntersectionAllowsAndDenies
{
    // What an error-code helper returns when the call succeeds: equal to no AWS error code.
    private const string Ok = "(no error: the call succeeded)";

    // IAM ends a denial with a pointer to a per-request authorization id, given twice (in a console URL
    // and on its own); every other character is graded.
    private const string AuthzTail = "\\. Go to https://[a-z0-9-]+\\.console\\.aws\\.amazon\\.com/iam/home\\?region=[a-z0-9-]+#/authorization-details/(\\w+) for complete details, or call the GetRequestAuthorizationDetails API with the following authorization id: \\1";

    /// <summary>
    /// An AssumeRole session's permissions are the intersection of role and session policy: with the role
    /// allowing two actions and the session policy one, the shared action succeeds and the other is denied
    /// with AccessDenied and the exact "no session policy allows" message.
    /// </summary>
    [Test]
    [DisplayName("sts.assume-role-session-policy-intersection-allows-and-denies")]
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

        // Poll until fn() fails with exactly `expected`; called only after a positive control proved the credential live
        // and the policy propagated, so a deadline miss is the verdict.
        async Task<string> PollDenied<T>(Func<Task<T>> fn, string expected, double timeoutS = 60.0, string what = "call")
        {
            return await Poll(
                () => ErrorCode(fn),
                c => c == expected,
                timeoutS,
                intervalS: 3.0,
                description: $"{what} became refused with {expected}");
        }

        async Task WaitCredsActive(Credentials creds)
        {
            // GetCallerIdentity needs no permissions, so it is the one safe liveness probe for a
            // deliberately narrow session; it absorbs credential propagation delay on real AWS.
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

        // Two read-only actions in different services so the decision is unambiguous.
        var (roleName, roleArn, roleId) = await CreateRole(iam, await TrustRoot(), Allow(new JsonArray("s3:ListAllMyBuckets", "iam:ListRoles")));

        // Positive control with no session policy: proves trust and identity policy propagated.
        var controlSess = Sess();
        var baseValue = await WaitAssumable(sts, roleArn, controlSess, new AssumeRoleRequest());
        await WaitCredsActive(((AssumeRoleResponse)baseValue!).Credentials);
        var baseS3 = ctx.S3Client(credentials: ((AssumeRoleResponse)baseValue!).Credentials);
        var baseIam = ctx.IamClient(credentials: ((AssumeRoleResponse)baseValue!).Credentials);
        await PollAllowed(() => baseS3.ListBucketsAsync(new ListBucketsRequest()), what: "unscoped session s3:ListAllMyBuckets");
        await PollAllowed(() => baseIam.ListRolesAsync(new ListRolesRequest()), what: "unscoped session iam:ListRoles");

        var scopedSess = Sess();
        var scoped = await sts.AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = roleArn,
            RoleSessionName = scopedSess,
            Policy = Dumps(Allow(new JsonArray((JsonNode?)"s3:ListAllMyBuckets"))),
        });
        Ensure(
            scoped.AssumedRoleUser.Arn.EndsWith($":assumed-role/{roleName}/{scopedSess}", StringComparison.Ordinal),
            $"the scoped session must be the SAME role as the control session; got {scoped.AssumedRoleUser.Arn}");
        await WaitCredsActive(scoped.Credentials);
        var scopedS3 = ctx.S3Client(credentials: scoped.Credentials);
        var scopedIam = ctx.IamClient(credentials: scoped.Credentials);

        // (a) the intersection must KEEP the action both policies allow.
        await PollAllowed(
            () => scopedS3.ListBucketsAsync(new ListBucketsRequest()),
            what: "s3:ListAllMyBuckets allowed by BOTH the role policy and the session policy");

        // (b) the intersection must DROP the action only the role policy allows.
        var denied = await PollDenied(
            () => scopedIam.ListRolesAsync(new ListRolesRequest()),
            "AccessDenied",
            what: "iam:ListRoles allowed by the role policy but NOT by the session policy");
        Ensure(
            denied == "AccessDenied",
            $"a session policy must NARROW the role's permissions, never leave them intact: iam:ListRoles returned {Py.Repr(denied)} instead of AccessDenied");

        string message = "";
        var succeeded1 = false;
        try
        {
            await scopedIam.ListRolesAsync(new ListRolesRequest());
            succeeded1 = true;
        }
        catch (AmazonServiceException exc)
        {
            message = exc.Message;
        }

        if (succeeded1)
        {
            throw Fail("iam:ListRoles succeeded for the scoped session after it was refused");
        }

        var expected = ExpectedDenial(
            message,
            $"User: {scoped.AssumedRoleUser.Arn} is not authorized to perform: iam:ListRoles on resource: arn:aws:iam::{await AccountId()}:role/ because no session policy allows the iam:ListRoles action");
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");

        // (c) the narrowing is scoped to the one session, not to the role.
        await PollAllowed(() => baseIam.ListRolesAsync(new ListRolesRequest()), what: "control session iam:ListRoles (still)");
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
