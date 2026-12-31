// Translated from behavioral/sts/check_assume_role_trust_policy_session_name_condition_enforced.py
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

/// <summary>sts.assume-role-trust-policy-session-name-condition-enforced</summary>
[Category("AwsEvaluationSuite")]
public sealed class AssumeRoleTrustPolicySessionNameConditionEnforced
{
    // What an error-code helper returns when the call succeeds: equal to no AWS error code.
    private const string Ok = "(no error: the call succeeded)";

    // STS caches an ALLOW decision for a (role, calling principal) pair for ~5 minutes: after a trust
    // policy is tightened, AssumeRole keeps succeeding for ~300s even though GetRole already returns
    // the new document. Every poll that waits for a trust-policy edit has to outlast that cache.
    private const double CacheDeadlineS = 600.0;

    /// <summary>
    /// A trust policy conditioned on sts:RoleSessionName refuses a different session name with AccessDenied
    /// and no credentials, still accepts the named one, and accepts the refused name again once the
    /// condition is removed.
    /// </summary>
    [Test]
    [DisplayName("sts.assume-role-trust-policy-session-name-condition-enforced")]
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

        var iam = ctx.Iam;

        var permittedSess = FidelityContext.UniqueName("sim2real-behav-ok-");
        var forbiddenSess = FidelityContext.UniqueName("sim2real-behav-no-");

        var (roleName, roleArn, roleId) = await CreateRole(iam, await TrustRoot());

        // Positive control on an unconditional trust policy: both session names work.
        await WaitAssumable(sts, roleArn, permittedSess, new AssumeRoleRequest());
        var before = await TryAssume(sts, roleArn, forbiddenSess, new AssumeRoleRequest());
        Ensure(
            before is AssumeRoleResponse,
            $"control failed: the unconditional trust policy must accept ANY session name, but RoleSessionName={forbiddenSess} returned {Py.Repr(before)}");

        // Add the sts:RoleSessionName condition.
        await iam.UpdateAssumeRolePolicyAsync(new UpdateAssumeRolePolicyRequest
        {
            RoleName = roleName,
            PolicyDocument = Dumps(await TrustRoot(condition: new JsonObject
            {
                ["StringEquals"] = new JsonObject { ["sts:RoleSessionName"] = permittedSess },
            })),
        });

        var (denied, deniedMessage) = await WaitAssumeCode(sts, roleArn, forbiddenSess, "AccessDenied", new AssumeRoleRequest());
        Ensure(
            denied is "AccessDenied",
            $"a trust policy conditioned on sts:RoleSessionName must refuse a different session name with AccessDenied; got {Py.Repr(denied)}");
        Ensure(
            deniedMessage == $"User: {(await Identity())!.Arn} is not authorized to perform: sts:AssumeRole on resource: {roleArn}",
            deniedMessage);
        Ensure(!(denied is AssumeRoleResponse), "AssumeRole ISSUED CREDENTIALS for a session name the trust policy forbids");

        // The permitted session name is unaffected by the tightening.
        var after = await Poll(
            () => TryAssume(sts, roleArn, permittedSess, new AssumeRoleRequest()),
            r => r is AssumeRoleResponse,
            CacheDeadlineS,
            intervalS: 5.0,
            description: $"RoleSessionName={permittedSess} still assumable after the tightening");
        Ensure(
            ((AssumeRoleResponse)after!).AssumedRoleUser.Arn.EndsWith($":assumed-role/{roleName}/{permittedSess}", StringComparison.Ordinal),
            ((AssumeRoleResponse)after!).AssumedRoleUser.Arn);

        // Remove the condition: the refused session name must succeed again, ruling out a sticky
        // per-name refusal instead of re-evaluating the trust policy.
        await iam.UpdateAssumeRolePolicyAsync(new UpdateAssumeRolePolicyRequest { RoleName = roleName, PolicyDocument = Dumps(await TrustRoot()) });
        var restored = await Poll(
            () => TryAssume(sts, roleArn, forbiddenSess, new AssumeRoleRequest()),
            r => r is AssumeRoleResponse,
            CacheDeadlineS,
            intervalS: 5.0,
            description: $"RoleSessionName={forbiddenSess} became assumable again after the condition was removed");
        Ensure(
            restored is AssumeRoleResponse,
            $"removing the sts:RoleSessionName condition must restore AssumeRole for the previously forbidden session name; got {Py.Repr(restored)}");
        Ensure(
            ((AssumeRoleResponse)restored!).AssumedRoleUser.Arn.EndsWith($":assumed-role/{roleName}/{forbiddenSess}", StringComparison.Ordinal),
            ((AssumeRoleResponse)restored!).AssumedRoleUser.Arn);
    }
}
