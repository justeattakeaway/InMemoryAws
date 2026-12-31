// Translated from behavioral/iam/check_iam_eval_deep_iam_1_tag_keys_set_operator_swap_inverts_denied.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.iam-eval-deep-iam-1-tag-keys-set-operator-swap-inverts-denied</summary>
[Category("AwsEvaluationSuite")]
public sealed class IamEvalDeepIam1TagKeysSetOperatorSwapInvertsDenied
{
    private const string Check = "iam-eval-deep-iam-1-tag-keys-set-operator-swap-inverts-denied";

    private const string Policy = "sim2real-behav-setop";
    private static readonly List<string> Keys = ["env", "tier"];
    private static readonly HashSet<string> Propagation = new() { "InvalidClientTokenId", "SignatureDoesNotMatch" };

    /// <summary>
    /// Swapping ForAllValues for ForAnyValue on aws:TagKeys [env, tier] inverts {env, owner} (denied, then
    /// applied) and a key-less GetUser (allowed, then denied); {env}, {env, tier} stay allowed and {owner}
    /// stays denied, with every TagUser outcome read back via ListUserTags. Reference:
    /// https://docs.aws.amazon.com/IAM/latest/UserGuide/reference_policies_condition-single-vs-multi-valued-context-keys.html
    /// </summary>
    [Test]
    [DisplayName("iam.iam-eval-deep-iam-1-tag-keys-set-operator-swap-inverts-denied")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var account = (await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;

        var target = FidelityContext.UniqueName("sim2real-behav-setop-tgt-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = target });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = target }));
        var targetArn = $"arn:aws:iam::{account}:user/{target}";

        var caller = FidelityContext.UniqueName("sim2real-behav-setop-caller-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = caller, Tags = [new IamTag { Key = "sim2real", Value = Check }] });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = caller }));
        var callerArn = $"arn:aws:iam::{account}:user/{caller}";

        await iam.PutUserPolicyAsync(new PutUserPolicyRequest
        {
            UserName = caller,
            PolicyName = Policy,
            PolicyDocument = Doc("ForAllValues:StringEquals", targetArn, callerArn, "iam:ListAttachedUserPolicies"),
        });
        ctx.OnCleanup(() => iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = caller, PolicyName = Policy }));

        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = caller })).AccessKey;
        ctx.OnCleanup(() => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = caller, AccessKeyId = key.AccessKeyId }));
        var me = ctx.IamClient(credentials: new BasicAWSCredentials(key.AccessKeyId, key.SecretAccessKey));

        async Task<string> Sentinel(string action)
        {
            if (action == "iam:ListAttachedUserPolicies")
            {
                return (await Outcome(() => me.ListAttachedUserPoliciesAsync(new ListAttachedUserPoliciesRequest { UserName = caller }))).Item1;
            }

            return (await Outcome(() => me.ListGroupsForUserAsync(new ListGroupsForUserRequest { UserName = caller }))).Item1;
        }

        async Task<(string, string?)> Tag(Dictionary<string, string> kv)
        {
            return await Outcome(() => me.TagUserAsync(new TagUserRequest
            {
                UserName = target,
                Tags = (kv.Select(x => (x.Key, x.Value))).Select(pair => new IamTag { Key = pair.Item1, Value = pair.Item2 }).ToList(),
            }));
        }

        var denyReason = $"User: {callerArn} is not authorized to perform: iam:TagUser on resource: user {target} because no identity-based policy allows the iam:TagUser action";

        void AssertDenied((string, string?) outcome, string what)
        {
            var (code, message) = outcome;
            Ensure(code == "AccessDenied", $"{what} must be AccessDenied; got {Py.Repr(outcome)}");
            var expected = WithAuthorizationDetails(denyReason, message);
            Ensure(
                message == expected,
                $"{what} must be refused for lack of an applicable allow ({Py.Repr(denyReason)}); got {Py.Repr(message)}");
        }

        // Propagation barrier: the read-back grant (same document) works as the minted user.
        await StreakOk(() => Outcome(() => TagsOf(me, target)), description: "the minted user's ListUserTags grant becomes effective");

        // ---- ForAllValues:StringEquals [env, tier]; over an empty key set ForAllValues is true.
        Ensure(await Tag(new Dictionary<string, string> { ["env"] = "a1" }) == ("OK", null), "ForAllValues: {env} is a subset of {env,tier}");
        await AwaitTags(me, target, new Dictionary<string, string> { ["env"] = "a1" }, "after {env:a1} the target carries exactly env=a1");
        Ensure(await Tag(new Dictionary<string, string> { ["env"] = "b1", ["tier"] = "t1" }) == ("OK", null), "ForAllValues: {env,tier} is a subset");
        var afterB = await AwaitTags(
            me,
            target,
            new Dictionary<string, string> { ["env"] = "b1", ["tier"] = "t1" },
            "after {env:b1,tier:t1} the target carries env=b1,tier=t1");
        AssertDenied(await Tag(new Dictionary<string, string> { ["env"] = "c1", ["owner"] = "o1" }), "ForAllValues: {env,owner} (owner outside the set)");
        var afterC = await TagsOf(me, target);
        Ensure(!afterC.ContainsKey("owner"), $"a denied TagUser must apply nothing; owner present: {Py.Repr(afterC)}");
        Ensure(Py.Equal(afterC, afterB), $"the denied {{env:c1,owner:o1}} must not partially apply env=c1; tags {Py.Repr(afterC)}");
        AssertDenied(await Tag(new Dictionary<string, string> { ["owner"] = "x1" }), "ForAllValues: {owner}");
        var absentAll = await Outcome(() => me.GetUserAsync(new GetUserRequest { UserName = target }));
        Ensure(
            absentAll == ("OK", null),
            $"ForAllValues over a request with NO aws:TagKeys is true, so GetUser must be allowed; got {Py.Repr(absentAll)}");

        // ---- Swap the operator in place: same policy name, same keys, ForAnyValue.
        await iam.PutUserPolicyAsync(new PutUserPolicyRequest
        {
            UserName = caller,
            PolicyName = Policy,
            PolicyDocument = Doc("ForAnyValue:StringEquals", targetArn, callerArn, "iam:ListGroupsForUser"),
        });
        JsonNode? stored = Document((await iam.GetUserPolicyAsync(new GetUserPolicyRequest { UserName = caller, PolicyName = Policy })).PolicyDocument);
        stored = Py.IsString(stored) ? JsonNode.Parse(stored!.GetValue<string>()) : stored;
        Ensure(
            JsonHas(stored!["Statement"]![0]!["Condition"], "ForAnyValue:StringEquals"),
            $"the stored document must now carry ForAnyValue; got {Py.Repr(stored)}");
        // Barrier: the new sentinel is allowed AND the old one denied, three times running, as the
        // minted user. No asserted outcome is read to decide that the swap has landed.
        var streak = new Dictionary<string, int> { ["n"] = 0 };

        async Task<int> Swapped()
        {
            var ok = await Sentinel("iam:ListGroupsForUser") == "OK" && await Sentinel("iam:ListAttachedUserPolicies") == "AccessDenied";
            streak["n"] = ok ? streak["n"] + 1 : 0;
            return streak["n"];
        }

        await Poll(
            Swapped,
            n => n >= 3,
            timeoutS: 120,
            intervalS: 2,
            description: "the ForAnyValue version replaces the ForAllValues one for the minted user");

        // ---- ForAnyValue:StringEquals [env, tier]; over an empty key set ForAnyValue is false.
        Ensure(await Tag(new Dictionary<string, string> { ["env"] = "a2" }) == ("OK", null), "ForAnyValue: {env} intersects {env,tier}");
        await AwaitTags(
            me,
            target,
            new Dictionary<string, string> { ["env"] = "a2", ["tier"] = "t1" },
            "after {env:a2} the target carries env=a2 (tier=t1 kept)");
        Ensure(await Tag(new Dictionary<string, string> { ["env"] = "b2", ["tier"] = "t2" }) == ("OK", null), "ForAnyValue: {env,tier} intersects");
        await AwaitTags(
            me,
            target,
            new Dictionary<string, string> { ["env"] = "b2", ["tier"] = "t2" },
            "after {env:b2,tier:t2} the target carries env=b2,tier=t2");
        var inverted = await Tag(new Dictionary<string, string> { ["env"] = "c2", ["owner"] = "o2" });
        Ensure(
            inverted == ("OK", null),
            $"INVERSION: {{env,owner}} was denied under ForAllValues and must be allowed under ForAnyValue (env matches); got {Py.Repr(inverted)}");
        await AwaitTags(
            me,
            target,
            new Dictionary<string, string> { ["env"] = "c2", ["tier"] = "t2", ["owner"] = "o2" },
            "the now-allowed {env:c2,owner:o2} is applied in full (owner present)");
        AssertDenied(await Tag(new Dictionary<string, string> { ["owner"] = "x2" }), "ForAnyValue: {owner} (no key in the set)");
        Ensure((await TagsOf(me, target))["owner"] == "o2", "the denied {owner:x2} must not overwrite owner");
        var absentAny = await Outcome(() => me.GetUserAsync(new GetUserRequest { UserName = target }));
        Ensure(
            absentAny.Item1 == "AccessDenied",
            $"INVERSION: ForAnyValue over a request with NO aws:TagKeys is false, so GetUser must now be AccessDenied; got {Py.Repr(absentAny)}");
        var noAllow = $"User: {callerArn} is not authorized to perform: iam:GetUser on resource: user {target} because no identity-based policy allows the iam:GetUser action";
        var absentMessage = absentAny.Item2;
        var expected = WithAuthorizationDetails(noAllow, absentMessage);
        Ensure(
            absentMessage == expected,
            $"the key-less GetUser denial must be for lack of an allow, exactly {Py.Repr(expected)}; got {Py.Repr(absentMessage)}");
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
    /// The user's full tag map (paginated); only credential-propagation codes are retried.
    /// </summary>
    private static async Task<Dictionary<string, string>> TagsOf(AmazonIdentityManagementServiceClient client, string user, int settleS = 60)
    {
        var deadline = FidelityTime.Monotonic() + settleS;

        while (true)
        {
            try
            {
                var outValue = new Dictionary<string, string>();

                await foreach (var page in client.Paginators.ListUserTags(new ListUserTagsRequest { UserName = user }).Responses)
                {
                    foreach (var t in (page.Tags ?? []))
                    {
                        outValue[t.Key] = t.Value;
                    }
                }

                return outValue;
            }
            catch (AmazonServiceException exc)
            {
                if (!Propagation.Contains(exc.ErrorCode) || FidelityTime.Monotonic() >= deadline)
                {
                    throw;
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(2));
            }
        }
    }

    /// <summary>
    /// Bounded read-after-write poll toward the exact expected tag map.
    /// </summary>
    private static async Task<Dictionary<string, string>> AwaitTags(AmazonIdentityManagementServiceClient client, string user, Dictionary<string, string> expected, string what)
    {
        return await Poll(() => TagsOf(client, user), t => Py.Equal(t, expected), timeoutS: 30, intervalS: 2, description: what);
    }

    /// <summary>
    /// The policy under test. `sentinel_action` is granted on the caller itself, unconditioned, and differs
    /// between the two versions: it is how the swap's propagation is observed without reading any outcome
    /// the check asserts.
    /// </summary>
    private static string Doc(string operatorValue, JsonNode? targetArn, JsonNode? callerArn, string sentinelAction)
    {
        var cond = new Dictionary<string, JsonNode?> { [operatorValue] = new JsonObject { ["aws:TagKeys"] = ToJson(Keys) } };
        return Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(
                new JsonObject
                {
                    ["Sid"] = "TagUnderTest",
                    ["Effect"] = "Allow",
                    ["Action"] = "iam:TagUser",
                    ["Resource"] = targetArn?.DeepClone(),
                    ["Condition"] = ToJson(cond),
                },
                new JsonObject
                {
                    ["Sid"] = "AbsentKeyProbe",
                    ["Effect"] = "Allow",
                    ["Action"] = "iam:GetUser",
                    ["Resource"] = targetArn?.DeepClone(),
                    ["Condition"] = ToJson(cond),
                },
                new JsonObject { ["Sid"] = "ReadBack", ["Effect"] = "Allow", ["Action"] = "iam:ListUserTags", ["Resource"] = targetArn?.DeepClone() },
                new JsonObject { ["Sid"] = "Sentinel", ["Effect"] = "Allow", ["Action"] = sentinelAction, ["Resource"] = callerArn?.DeepClone() }),
        });
    }

    /// <summary>
    /// IAM's access-denied text: `base` followed by a pointer to the per-request authorization id, the one
    /// opaque token read back from the message; the console link names us-east-1.
    /// </summary>
    private static string WithAuthorizationDetails(string baseValue, string? message)
    {
        var region = "us-east-1";
        var marker = "authorization id: ";
        var authId = !string.IsNullOrEmpty(message) && message!.Contains(marker, StringComparison.Ordinal) ? Py.RSplit(message, marker, 1)[^1] : "<absent>";
        return $"{Py.Str(baseValue)}. Go to https://{region}.console.aws.amazon.com/iam/home?region={region}#/authorization-details/{authId} for complete details, or call the GetRequestAuthorizationDetails API with the following authorization id: {authId}";
    }
}
