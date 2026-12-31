// Translated from behavioral/sts/check_assume_role_transitive_tag_survives_role_chaining.py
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

/// <summary>sts.assume-role-transitive-tag-survives-role-chaining</summary>
[Category("AwsEvaluationSuite")]
public sealed class AssumeRoleTransitiveTagSurvivesRoleChaining
{
    // What an error-code helper returns when the call succeeds: equal to no AWS error code.
    private const string Ok = "(no error: the call succeeded)";

    // STS caches an ALLOW decision for a (role, calling principal) pair for ~5 minutes: after
    // update_assume_role_policy tightens a trust policy, AssumeRole keeps succeeding for ~300s even
    // though GetRole already returns the new document. Every poll that waits for a trust-policy
    // edit to become observable has to outlast that cache.

    /// <summary>
    /// A tag named in TransitiveTagKeys survives role chaining and decides a condition in the chained
    /// session while a non-transitive tag does not; the chained assume also needs sts:TagSession on the
    /// target's trust policy. Reference:
    /// https://docs.aws.amazon.com/IAM/latest/UserGuide/id_session-tags.html
    /// </summary>
    [Test]
    [DisplayName("sts.assume-role-transitive-tag-survives-role-chaining")]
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
            // deliberately narrow session; fresh credentials can take up to ~120s to become active.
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

        JsonNode? Allow(List<string> actions, string resource = "*", JsonNode? condition = null)
        {
            JsonNode? stmt = new JsonObject { ["Effect"] = "Allow", ["Action"] = ToJson(actions), ["Resource"] = resource };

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

        string Sess()
        {
            return FidelityContext.UniqueName("sim2real-behav-sess-");
        }

        var iam = ctx.Iam;

        var transKey = "sim2real-trans";
        var transVal = "t1";
        var plainKey = "sim2real-nontrans";
        var plainVal = "t2";

        // Role B allows the action unconditionally, so outcomes are decided by the session policy's
        // condition on the propagated tag. Its trust policy must also allow sts:TagSession because
        // the chained assume carries transitive tags forward and so is itself a tagging call.
        var (roleBName, roleBArn, bId) = await CreateRole(
            iam,
            await TrustRoot(actions: ["sts:AssumeRole", "sts:TagSession"]),
            Allow(["s3:ListAllMyBuckets"]));
        // Role B_plain differs only in omitting sts:TagSession from its trust policy.
        var (roleBpName, roleBpArn, bpId) = await CreateRole(iam, await TrustRoot(actions: ["sts:AssumeRole"]), Allow(["s3:ListAllMyBuckets"]));
        // Role A may assume both Bs (with tagging) and may itself list buckets (first-hop control).
        var (roleAName, roleAArn, aId) = await CreateRole(
            iam,
            await TrustRoot(actions: ["sts:AssumeRole", "sts:TagSession"]),
            inlinePolicy: new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(
                    new JsonObject { ["Effect"] = "Allow", ["Action"] = new JsonArray((JsonNode?)"s3:ListAllMyBuckets"), ["Resource"] = "*" },
                    new JsonObject
                    {
                        ["Effect"] = "Allow",
                        ["Action"] = new JsonArray("sts:AssumeRole", "sts:TagSession"),
                        ["Resource"] = new JsonArray(roleBArn, roleBpArn),
                    }),
            });

        // Positive control, hop 1: role A is assumable with both tags.
        var first = await Poll(
            () => TryAssume(
                sts,
                roleAArn,
                Sess(),
                new AssumeRoleRequest
                {
                    Tags = [new StsTag { Key = transKey, Value = transVal }, new StsTag { Key = plainKey, Value = plainVal }],
                    TransitiveTagKeys = [transKey],
                }),
            r => r is AssumeRoleResponse,
            timeoutS: 180.0,
            intervalS: 3.0,
            description: "role A became assumable with session tags + TransitiveTagKeys");
        await WaitCredsActive(((AssumeRoleResponse)first!).Credentials);
        var firstS3 = ctx.S3Client(credentials: ((AssumeRoleResponse)first!).Credentials);
        await PollAllowed(() => firstS3.ListBucketsAsync(new ListBucketsRequest()), what: "first-hop session s3:ListAllMyBuckets");

        // Chained AssumeRole is issued BY the first session, never by the ambient caller.
        var chainSts = ctx.StsClient(credentials: ((AssumeRoleResponse)first!).Credentials);

        string ChainedPolicy(string condKey, JsonNode? condVal)
        {
            return Dumps(Allow(
                ["s3:ListAllMyBuckets"],
                condition: new JsonObject { ["StringEquals"] = new JsonObject { [$"aws:PrincipalTag/{Py.Str(condKey)}"] = condVal?.DeepClone() } }));
        }

        async Task<AmazonS3Client> ChainedS3(string condKey, string condVal)
        {
            var resp = await Poll(
                () => TryAssume(chainSts, roleBArn, Sess(), new AssumeRoleRequest { Policy = ChainedPolicy(condKey, ToJson(condVal)) }),
                r => r is AssumeRoleResponse,
                timeoutS: 180.0,
                intervalS: 3.0,
                description: $"chained AssumeRole into {roleBName} succeeded");
            await WaitCredsActive(((AssumeRoleResponse)resp!).Credentials);
            return ctx.S3Client(credentials: ((AssumeRoleResponse)resp!).Credentials);
        }

        // The chained assume needs sts:TagSession on the target even though it passes no Tags: the
        // transitive tags are forwarded automatically.
        try
        {
            await chainSts.AssumeRoleAsync(new AssumeRoleRequest
            {
                RoleArn = roleBpArn,
                RoleSessionName = Sess(),
                Policy = ChainedPolicy(transKey, transVal),
            });
            throw Fail(
                $"a chained AssumeRole carrying transitive tags forward must be authorized for sts:TagSession on the TARGET role's trust policy; {roleBpName} trusts only sts:AssumeRole, so the chained assume must be refused -- it succeeded instead");
        }
        catch (AmazonServiceException exc)
        {
            var err = exc;
            Ensure(
                err.ErrorCode == "AccessDenied",
                $"the chained assume into {roleBpName} must be refused with AccessDenied, got {Py.Repr(err.ErrorCode)}: {Py.Repr(err.Message)}");
            var expected = $"User: {((AssumeRoleResponse)first!).AssumedRoleUser.Arn} is not authorized to perform: sts:TagSession on resource: {roleBpArn}";
            Ensure(
                err.Message == expected,
                $"the refusal must name the implicitly-required action sts:TagSession -- that is what identifies the transitive-tag forwarding as the cause rather than the assume itself; expected {Py.Repr(expected)}, got {Py.Repr(err.Message)}");
        }

        // Positive control, hop 2: the transitive tag is present in the chained session.
        var chainedTransitive = await ChainedS3(transKey, transVal);
        await PollAllowed(
            () => chainedTransitive.ListBucketsAsync(new ListBucketsRequest()),
            what: $"chained session condition on transitive aws:PrincipalTag/{transKey}");

        // The non-transitive tag must not have crossed the chain, so its condition cannot match.
        var chainedPlain = await ChainedS3(plainKey, plainVal);
        var code = await PollDenied(
            () => chainedPlain.ListBucketsAsync(new ListBucketsRequest()),
            "AccessDenied",
            what: $"chained session condition on non-transitive aws:PrincipalTag/{plainKey}");
        Ensure(
            code == "AccessDenied",
            $"a session tag NOT listed in TransitiveTagKeys must not survive role chaining into {roleBName}; the chained session satisfied a condition on aws:PrincipalTag/{plainKey} and returned {Py.Repr(code)} instead of AccessDenied");

        await PollAllowed(
            () => chainedTransitive.ListBucketsAsync(new ListBucketsRequest()),
            what: $"chained transitive-tag session from {roleAName} (still)");
    }
}
