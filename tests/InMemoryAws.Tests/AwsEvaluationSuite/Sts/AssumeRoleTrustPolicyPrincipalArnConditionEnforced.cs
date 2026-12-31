// Translated from behavioral/sts/check_assume_role_trust_policy_principal_arn_condition_enforced.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.assume-role-trust-policy-principal-arn-condition-enforced</summary>
[Category("AwsEvaluationSuite")]
public sealed class AssumeRoleTrustPolicyPrincipalArnConditionEnforced
{
    // What an error-code helper returns when the call succeeds: equal to no AWS error code.
    private const string Ok = "(no error: the call succeeded)";

    // STS caches an ALLOW decision for a (role, calling principal) pair for ~5 minutes: after a trust
    // policy is tightened, AssumeRole keeps succeeding for ~300s even though GetRole already returns
    // the new document. Every poll that waits for a trust-policy edit has to outlast that cache.
    private const double CacheDeadlineS = 600.0;

    /// <summary>
    /// A trust policy conditioned on aws:PrincipalArn: unconditional allows, pinned to another principal
    /// refuses with AccessDenied, pinned to the caller's own principal allows again -- so the key is
    /// evaluated, not denied merely because a Condition block is present.
    /// </summary>
    [Test]
    [DisplayName("sts.assume-role-trust-policy-principal-arn-condition-enforced")]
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

        // Bounded poll to a condition; raises on deadline miss.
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

        // The value real AWS puts in aws:PrincipalArn for this caller: for an assumed-role session that is the ROLE arn,
        // not the assumed-role arn.
        async Task<string> CallerPrincipalArn()
        {
            var arn = (await Identity())!.Arn;

            if (arn.Contains(":assumed-role/", StringComparison.Ordinal))
            {
                var roleName = arn.Split(":assumed-role/", 1 + 1).ToList()[1].Split("/", 1 + 1).ToList()[0];
                return $"arn:aws:iam::{await AccountId()}:role/{roleName}";
            }

            return arn;
        }

        List<IamTag> TagsKv()
        {
            return [new IamTag { Key = "sim2real:managed", Value = "true" }, new IamTag { Key = "sim2real:prefix", Value = "sim2real-behav" }];
        }

        async Task<JsonNode?> TrustRoot(JsonNode? condition = null, List<string>? actions = null)
        {
            JsonNode? stmt = new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{await AccountId()}:root" },
                ["Action"] = actions is not null ? ToJson(actions) : new JsonArray((JsonNode?)"sts:AssumeRole"),
            };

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

        // Create a role, register its teardown immediately, return (name, arn, id).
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

        // The AssumeRole response dict on success, or the error code string on failure (so a code result also proves no
        // credentials were issued).
        async Task<object?> TryAssume(AmazonSecurityTokenServiceClient client, string roleArn, string sessionName, AssumeRoleRequest kw, Dictionary<string, string>? seen = null)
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
                if (seen is not null)
                {
                    seen!["message"] = exc.Message;
                }

                return exc.ErrorCode;
            }
        }

        async Task<object?> WaitAssumable(AmazonSecurityTokenServiceClient client, string roleArn, string sessionName, AssumeRoleRequest kw)
        {
            // IAM trust-policy propagation: the first AssumeRole against a new or just-updated role
            // fails for seconds, so a negative must follow a positive control on the same role.
            return await Poll(
                () => TryAssume(client, roleArn, sessionName, kw),
                r => r is AssumeRoleResponse,
                timeoutS: 180.0,
                intervalS: 3.0,
                description: $"role {roleArn} became assumable");
        }

        async Task<(object?, string)> WaitAssumeCode(AmazonSecurityTokenServiceClient client, string roleArn, string sessionName, object? expected, AssumeRoleRequest kw)
        {
            // A just-tightened trust policy keeps allowing until STS's ~5-minute cached decision
            // expires (refusal observed at ~302s), so the deadline is _CACHE_DEADLINE_S.
            var seen = new Dictionary<string, string>();
            var result = await Poll(
                () => TryAssume(client, roleArn, sessionName, kw, seen),
                r => Py.Equal(r, expected),
                CacheDeadlineS,
                intervalS: 5.0,
                description: $"AssumeRole on {roleArn} began returning {Py.Str(expected)}");
            return (result, seen!.GetValueOrDefault("message", ""));
        }

        string Sess()
        {
            return FidelityContext.UniqueName("sim2real-behav-sess-");
        }

        var iam = ctx.Iam;

        var callerArn = await CallerPrincipalArn();
        // A well-formed, in-account, nonexistent user ARN, so the request reaches policy evaluation.
        var otherArn = $"arn:aws:iam::{await AccountId()}:user/{FidelityContext.UniqueName("sim2real-behav-not-caller-")}";
        Ensure(otherArn != callerArn, otherArn);

        var (roleName, roleArn, roleId) = await CreateRole(iam, await TrustRoot());

        // Positive control on the unconditional trust policy.
        await WaitAssumable(sts, roleArn, Sess(), new AssumeRoleRequest());

        // Pin aws:PrincipalArn to a principal that is NOT the caller.
        await iam.UpdateAssumeRolePolicyAsync(new UpdateAssumeRolePolicyRequest
        {
            RoleName = roleName,
            PolicyDocument = Dumps(await TrustRoot(condition: new JsonObject
            {
                ["StringEquals"] = new JsonObject { ["aws:PrincipalArn"] = otherArn },
            })),
        });
        var (denied, deniedMessage) = await WaitAssumeCode(sts, roleArn, Sess(), "AccessDenied", new AssumeRoleRequest());
        Ensure(
            denied is "AccessDenied",
            $"a trust policy pinning aws:PrincipalArn to another principal must refuse this caller with AccessDenied; got {Py.Repr(denied)} (no credentials may be issued)");
        Ensure(
            deniedMessage == $"User: {(await Identity())!.Arn} is not authorized to perform: sts:AssumeRole on resource: {roleArn}",
            deniedMessage);

        // Pin aws:PrincipalArn to the caller's own principal: the assume must work again.
        await iam.UpdateAssumeRolePolicyAsync(new UpdateAssumeRolePolicyRequest
        {
            RoleName = roleName,
            PolicyDocument = Dumps(await TrustRoot(condition: new JsonObject
            {
                ["StringEquals"] = new JsonObject { ["aws:PrincipalArn"] = callerArn },
            })),
        });
        var matchedSess = Sess();
        // Rewriting the condition to MATCH the caller is another trust-policy edit, so the
        // ~5-minute decision cache (see _CACHE_DEADLINE_S) applies in this direction too.
        var allowed = await Poll(
            () => TryAssume(sts, roleArn, matchedSess, new AssumeRoleRequest()),
            r => r is AssumeRoleResponse,
            CacheDeadlineS,
            intervalS: 5.0,
            description: "AssumeRole succeeded once aws:PrincipalArn matched the caller");
        Ensure(
            ((AssumeRoleResponse)allowed!).AssumedRoleUser.Arn.EndsWith($":assumed-role/{roleName}/{matchedSess}", StringComparison.Ordinal),
            ((AssumeRoleResponse)allowed!).AssumedRoleUser.Arn);
    }
}
