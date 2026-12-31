// Translated from behavioral/sts/check_assume_role_trust_policy_mfa_condition_refuses_non_mfa_assume.py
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

/// <summary>sts.assume-role-trust-policy-mfa-condition-refuses-non-mfa-assume</summary>
[Category("AwsEvaluationSuite")]
public sealed class AssumeRoleTrustPolicyMfaConditionRefusesNonMfaAssume
{
    // What an error-code helper returns when the call succeeds: equal to no AWS error code.
    private const string Ok = "(no error: the call succeeded)";

    // STS caches an ALLOW decision for a (role, calling principal) pair for ~5 minutes: after
    // update_assume_role_policy tightens a trust policy, AssumeRole keeps succeeding for ~300s even
    // though GetRole already returns the new document. Every poll that waits for a trust-policy
    // edit to become observable has to outlast that cache.
    private const double CacheDeadlineS = 600.0;

    /// <summary>
    /// A trust policy requiring aws:MultiFactorAuthPresent refuses a non-MFA AssumeRole with AccessDenied,
    /// and the same role becomes assumable again once the condition is removed.
    /// </summary>
    [Test]
    [DisplayName("sts.assume-role-trust-policy-mfa-condition-refuses-non-mfa-assume")]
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
            // Trust-policy propagation lags seconds after create/update; a negative asserted before
            // this positive control could pass only because propagation had not completed.
            return await Poll(
                () => TryAssume(client, roleArn, sessionName, kw),
                r => r is AssumeRoleResponse,
                timeoutS: 180.0,
                intervalS: 3.0,
                description: $"role {roleArn} became assumable");
        }

        async Task<(object?, string?)> WaitAssumeCode(AmazonSecurityTokenServiceClient client, string roleArn, string sessionName, object? expected, AssumeRoleRequest kw)
        {
            // The inverse, for a trust policy we just tightened: STS keeps serving a cached allow for
            // a role/principal pair for ~5 minutes, so this polls to _CACHE_DEADLINE_S.
            var seen = new Dictionary<string, string>();
            var result = await Poll(
                () => TryAssume(client, roleArn, sessionName, kw, seen),
                r => Py.Equal(r, expected),
                CacheDeadlineS,
                intervalS: 5.0,
                description: $"AssumeRole on {roleArn} began returning {Py.Str(expected)}");
            return (result, seen.GetValueOrDefault("message"));
        }

        string Sess()
        {
            return FidelityContext.UniqueName("sim2real-behav-sess-");
        }

        var iam = ctx.Iam;

        var (roleName, roleArn, roleId) = await CreateRole(iam, await TrustRoot());

        // Positive control: the role is live, so a later refusal cannot be blamed on propagation.
        await WaitAssumable(sts, roleArn, Sess(), new AssumeRoleRequest());

        await iam.UpdateAssumeRolePolicyAsync(new UpdateAssumeRolePolicyRequest
        {
            RoleName = roleName,
            PolicyDocument = Dumps(await TrustRoot(condition: new JsonObject
            {
                ["Bool"] = new JsonObject { ["aws:MultiFactorAuthPresent"] = "true" },
            })),
        });
        var (denied, deniedMessage) = await WaitAssumeCode(sts, roleArn, Sess(), "AccessDenied", new AssumeRoleRequest());
        Ensure(
            denied is "AccessDenied",
            $"a trust policy requiring aws:MultiFactorAuthPresent must refuse a non-MFA AssumeRole with AccessDenied and issue no credentials; got {Py.Repr(denied)}");
        Ensure(
            deniedMessage == $"User: {(await Identity())!.Arn} is not authorized to perform: sts:AssumeRole on resource: {roleArn}",
            deniedMessage);

        await iam.UpdateAssumeRolePolicyAsync(new UpdateAssumeRolePolicyRequest { RoleName = roleName, PolicyDocument = Dumps(await TrustRoot()) });
        var restoredSess = Sess();
        // Removing the condition is another trust-policy edit, so the ~5-minute decision cache
        // (see _CACHE_DEADLINE_S) applies in the DENY -> ALLOW direction too.
        var allowed = await Poll(
            () => TryAssume(sts, roleArn, restoredSess, new AssumeRoleRequest()),
            r => r is AssumeRoleResponse,
            CacheDeadlineS,
            intervalS: 5.0,
            description: "AssumeRole succeeded again once the MFA condition was removed");
        Ensure(
            ((AssumeRoleResponse)allowed!).AssumedRoleUser.Arn.EndsWith($":assumed-role/{roleName}/{restoredSess}", StringComparison.Ordinal),
            ((AssumeRoleResponse)allowed!).AssumedRoleUser.Arn);
    }
}
