// Translated from behavioral/sts/check_assume_role_session_tags_require_tag_session_permission.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;
using StsTag = Amazon.SecurityToken.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.assume-role-session-tags-require-tag-session-permission</summary>
[Category("AwsEvaluationSuite")]
public sealed class AssumeRoleSessionTagsRequireTagSessionPermission
{
    /// <summary>
    /// AssumeRole with session Tags is AccessDenied, with a message naming sts:TagSession, when the trust
    /// policy grants only sts:AssumeRole; the same AssumeRole without Tags succeeds.
    /// </summary>
    [Test]
    [DisplayName("sts.assume-role-session-tags-require-tag-session-permission")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);

        var sts = ctx.Sts;

        async Task<(string Code, string Message)> ErrorDetail<T>(Func<Task<T>> fn)
        {
            T result = default!;
            try
            {
                result = await fn();
            }
            catch (Exception exc)
            {
                if (exc is AmazonServiceException error)
                {
                    return (error.ErrorCode, error.Message);
                }

                return (exc.GetType().Name, exc.Message);
            }

            throw Fail($"session tagging must be denied without sts:TagSession, but the call SUCCEEDED and returned {Py.Repr(result)}");
        }

        async Task<T> PollUntil<T>(Func<Task<T>> probe, Func<T, bool> predicate, int timeoutS = 60, double intervalS = 1.0, string description = "condition")
        {
            var deadline = FidelityTime.Monotonic() + timeoutS;
            T last = default!;

            while (FidelityTime.Monotonic() < deadline)
            {
                last = await probe();

                if (predicate(last))
                {
                    return last;
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            }

            throw Fail($"{description} not met within {timeoutS}s. Last result: {Py.Repr(last)}");
        }

        async Task<string> AccountId()
        {
            return (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;
        }

        List<IamTag> TagsKv()
        {
            return [new IamTag { Key = "sim2real:managed", Value = "true" }, new IamTag { Key = "sim2real:prefix", Value = "sim2real-behav" }];
        }

        async Task<JsonNode?> DefaultTrustPolicy()
        {
            // Trust the current account root for the three session actions we exercise.
            var accountId = await AccountId();
            return new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{accountId}:root" },
                    ["Action"] = new JsonArray("sts:AssumeRole", "sts:TagSession", "sts:SetSourceIdentity"),
                }),
            };
        }

        async Task WaitRoleAssumable(string roleArn, int timeoutS = 120, double intervalS = 3.0)
        {
            async Task<bool?> Probe()
            {
                try
                {
                    await sts.AssumeRoleAsync(new AssumeRoleRequest
                    {
                        RoleArn = roleArn,
                        RoleSessionName = FidelityContext.UniqueName("sim2real-behav-probe-"),
                    });
                    return true;
                }
                catch (Exception)
                {
                    return false;
                }
            }

            await PollUntil(Probe, v => v == true, timeoutS, intervalS, $"role {roleArn} became assumable");
        }

        AmazonIdentityManagementServiceClient iam = default!;
        async Task<(string, string)> CreateAssumableRole(JsonNode? trustPolicy = null, int maxSessionDuration = 3600, JsonNode? inlinePolicy = null)
        {
            var roleName = FidelityContext.UniqueName("sim2real-behav-sts-role-");
            JsonNode? policy = trustPolicy ?? await DefaultTrustPolicy();
            var resp = await iam.CreateRoleAsync(new CreateRoleRequest
            {
                RoleName = roleName,
                AssumeRolePolicyDocument = Dumps(policy),
                MaxSessionDuration = maxSessionDuration,
                Tags = TagsKv(),
            });

            async Task DropRole()
            {
                // NoSuchEntity means the role or policy is already gone; anything else is a real failure.
                try
                {
                    foreach (var pname in ((await iam.ListRolePoliciesAsync(new ListRolePoliciesRequest { RoleName = roleName })).PolicyNames ?? []))
                    {
                        try
                        {
                            await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = roleName, PolicyName = pname });
                        }
                        catch (NoSuchEntityException){  }
                    }

                    await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName });
                }
                catch (NoSuchEntityException){  }
            }

            ctx.OnCleanup(DropRole);
            var roleArn = resp.Role.Arn;

            if (inlinePolicy is not null)
            {
                await iam.PutRolePolicyAsync(new PutRolePolicyRequest
                {
                    RoleName = roleName,
                    PolicyName = "inline",
                    PolicyDocument = Dumps(inlinePolicy),
                });
            }

            await WaitRoleAssumable(roleArn);
            return (roleName, roleArn);
        }

        async Task<JsonNode?> TrustPolicyForAccount(string? actions = null, JsonNode? extraCondition = null)
        {
            var accountId = await AccountId();
            JsonNode? stmt = new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{accountId}:root" },
                ["Action"] = actions is not null ? actions : "sts:AssumeRole",
            };

            if (extraCondition is not null)
            {
                stmt!["Condition"] = extraCondition?.DeepClone();
            }

            return new JsonObject { ["Version"] = "2012-10-17", ["Statement"] = new JsonArray((JsonNode?)stmt?.DeepClone()) };
        }

        iam = ctx.Iam;

        var trust = await TrustPolicyForAccount(actions: "sts:AssumeRole");
        // Positive control: _create_assumable_role polls untagged AssumeRole until it succeeds.
        var (roleName, roleArn) = await CreateAssumableRole(trust?.DeepClone());

        List<StsTag> sessionTags = [new StsTag { Key = "team", Value = "a" }];

        async Task<AssumeRoleResponse> TaggedAssume()
        {
            return await sts.AssumeRoleAsync(new AssumeRoleRequest
            {
                RoleArn = roleArn,
                RoleSessionName = FidelityContext.UniqueName("sim2real-behav-sess-"),
                Tags = sessionTags,
            });
        }

        var callerArn = (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Arn;
        var expectedMessage = $"User: {callerArn} is not authorized to perform: sts:TagSession on resource: {roleArn}";
        // A replica still catching up to the new role denies the BASE AssumeRole action itself: a
        // propagation artifact, not the TagSession answer being polled for.
        var propagationMessage = $"User: {callerArn} is not authorized to perform: sts:AssumeRole on resource: {roleArn}";
        var transient = new HashSet<string>
        {
            "Throttling",
            "ThrottlingException",
            "RequestLimitExceeded",
            "TooManyRequestsException",
            "EndpointConnectionError",
            "ConnectionError",
            "ConnectTimeoutError",
            "ReadTimeoutError",
        };

        bool IsTerminal((string Code, string Message) v)
        {
            var (code, message) = v;

            if (transient.Contains(code))
            {
                return false;
            }

            return code != "AccessDenied" || message != propagationMessage;
        }

        var (code, message) = await PollUntil(
            () => ErrorDetail(TaggedAssume),
            IsTerminal,
            timeoutS: 60,
            intervalS: 3.0,
            description: "the AssumeRole+Tags denial reaches a stable terminal code");
        Ensure(
            code == "AccessDenied",
            $"session tagging must require sts:TagSession in the trust policy, got code={Py.Repr(code)} message={Py.Repr(message)}");
        Ensure(
            message == expectedMessage,
            $"the denial must be ATTRIBUTED to sts:TagSession specifically -- otherwise 'rejects tagged AssumeRole' is indistinguishable from 'rejects every AssumeRole'; expected {Py.Repr(expectedMessage)}, got {Py.Repr(message)}");
    }
}
