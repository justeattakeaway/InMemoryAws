// Translated from behavioral/sts/check_assume_role_session_tag_decides_policy_condition.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Amazon.SecurityToken;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;
using StsTag = Amazon.SecurityToken.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.assume-role-session-tag-decides-policy-condition</summary>
[Category("AwsEvaluationSuite")]
public sealed class AssumeRoleSessionTagDecidesPolicyCondition
{
    // What an error-code helper returns when the call succeeds: equal to no AWS error code.
    private const string Ok = "(no error: the call succeeded)";

    /// <summary>
    /// An AssumeRole session tag becomes aws:PrincipalTag/&lt;key&gt; and decides a session-policy
    /// condition: matching value allows, mismatched value denies, absent tag denies. The allow case rules
    /// out a target that denies whenever it sees a condition key it does not understand.
    /// </summary>
    [Test]
    [DisplayName("sts.assume-role-session-tag-decides-policy-condition")]
    [KnownFidelityGap(FidelityGap.IamEnforcement, "S3 does not apply the caller's IAM policies: a condition on a session tag never refuses ListBuckets")]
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

        // Poll until fn() succeeds, so a transient InvalidClientTokenId or an unpropagated policy is not read as a
        // denial.
        async Task<string> PollAllowed<T>(Func<Task<T>> fn, double timeoutS = 120.0, string what = "call")
        {
            return await Poll(() => ErrorCode(fn), c => c == Ok, timeoutS, intervalS: 3.0, description: $"{what} became permitted");
        }

        // Poll until fn() fails with exactly `expected`, returning (code, message). Called only after a positive control
        // has proven the credential live and the policy propagated, so the deadline is short.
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
            // GetCallerIdentity needs no permissions, so it is a safe liveness probe for a session
            // whose permissions are deliberately narrow.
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

        string Sess()
        {
            return FidelityContext.UniqueName("sim2real-behav-sess-");
        }

        var iam = ctx.Iam;

        var tagKey = "sim2real-env";
        var (roleName, roleArn, roleId) = await CreateRole(
            iam,
            await TrustRoot(actions: ["sts:AssumeRole", "sts:TagSession"]),
            Allow(new JsonArray((JsonNode?)"s3:ListAllMyBuckets")));

        // The session policy allows the action ONLY when the principal tag matches. The role's own
        // policy allows it unconditionally, so every outcome below is decided by the condition.
        var conditional = Allow(
            new JsonArray((JsonNode?)"s3:ListAllMyBuckets"),
            condition: new JsonObject { ["StringEquals"] = new JsonObject { [$"aws:PrincipalTag/{tagKey}"] = "allowed" } });

        async Task<(AmazonS3Client, string)> SessionWithTags(List<StsTag>? tagsKv)
        {
            var kw = new AssumeRoleRequest { Policy = Dumps(conditional) };

            if (tagsKv is not null)
            {
                kw.Tags = tagsKv;
            }

            var resp = await Poll(
                () => TryAssume(sts, roleArn, Sess(), kw),
                r => r is AssumeRoleResponse,
                timeoutS: 180.0,
                intervalS: 3.0,
                description: "AssumeRole with a session policy + session tags succeeded");
            await WaitCredsActive(((AssumeRoleResponse)resp!).Credentials);
            return (ctx.S3Client(credentials: ((AssumeRoleResponse)resp!).Credentials), ((AssumeRoleResponse)resp!).AssumedRoleUser.Arn);
        }

        // Positive control: the tag is present and matches.
        var (matched, matchedArn) = await SessionWithTags([new StsTag { Key = tagKey, Value = "allowed" }]);
        await PollAllowed(
            () => matched.ListBucketsAsync(new ListBucketsRequest()),
            what: $"s3:ListAllMyBuckets with aws:PrincipalTag/{tagKey}=allowed");

        // Only the tag value differs.
        var (mismatched, mismatchedArn) = await SessionWithTags([new StsTag { Key = tagKey, Value = "blocked" }]);
        var (codeMismatch, messageMismatch) = await PollDenied(
            () => mismatched.ListBucketsAsync(new ListBucketsRequest()),
            "AccessDenied",
            what: $"s3:ListAllMyBuckets with aws:PrincipalTag/{tagKey}=blocked");
        Ensure(
            codeMismatch == "AccessDenied",
            $"a session tag whose value fails the session policy's StringEquals condition must deny; got {Py.Repr(codeMismatch)}");
        Ensure(
            messageMismatch == $"User: {mismatchedArn} is not authorized to perform: s3:ListAllMyBuckets because no session policy allows the s3:ListAllMyBuckets action",
            messageMismatch);

        // An absent condition key must not satisfy StringEquals.
        var (untagged, untaggedArn) = await SessionWithTags(null);
        var (codeAbsent, messageAbsent) = await PollDenied(
            () => untagged.ListBucketsAsync(new ListBucketsRequest()),
            "AccessDenied",
            what: $"s3:ListAllMyBuckets with aws:PrincipalTag/{tagKey} absent");
        Ensure(codeAbsent == "AccessDenied", $"an absent aws:PrincipalTag must not satisfy a StringEquals condition; got {Py.Repr(codeAbsent)}");
        Ensure(
            messageAbsent == $"User: {untaggedArn} is not authorized to perform: s3:ListAllMyBuckets because no session policy allows the s3:ListAllMyBuckets action",
            messageAbsent);

        // The matched session is unaffected by the two denied sessions.
        await PollAllowed(() => matched.ListBucketsAsync(new ListBucketsRequest()), what: "matched-tag session (still)");
    }
}
