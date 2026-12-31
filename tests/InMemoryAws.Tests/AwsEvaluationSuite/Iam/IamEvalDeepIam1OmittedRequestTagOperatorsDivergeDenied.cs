// Translated from behavioral/iam/check_iam_eval_deep_iam_1_omitted_request_tag_operators_diverge_denied.py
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

/// <summary>iam.iam-eval-deep-iam-1-omitted-request-tag-operators-diverge-denied</summary>
[Category("AwsEvaluationSuite")]
public sealed class IamEvalDeepIam1OmittedRequestTagOperatorsDivergeDenied
{
    private const string Check = "iam-eval-deep-iam-1-omitted-request-tag-operators-diverge-denied";

    private const string Policy = "sim2real-behav-omitted-key";
    private static readonly HashSet<string> Propagation = new() { "InvalidClientTokenId", "SignatureDoesNotMatch" };
    private const string Allowed = "allowed";
    private const string Denied = "denied";
    // operator label -> (condition block over aws:RequestTag/env)
    private static readonly JsonObject Operators = new JsonObject
    {
        ["StringEquals"] = new JsonObject { ["StringEquals"] = new JsonObject { ["aws:RequestTag/env"] = "prod" } },
        ["StringEqualsIfExists"] = new JsonObject { ["StringEqualsIfExists"] = new JsonObject { ["aws:RequestTag/env"] = "prod" } },
        ["Null"] = new JsonObject { ["Null"] = new JsonObject { ["aws:RequestTag/env"] = "true" } },
    };
    // probe label -> tags sent on TagUser. "omitted" never carries an env key at all.
    private static readonly JsonObject Probes = new JsonObject
    {
        ["omitted"] = new JsonObject { ["tier"] = "gold" },
        ["present-match"] = new JsonObject { ["env"] = "prod" },
        ["present-mismatch"] = new JsonObject { ["env"] = "dev" },
    };
    // Outcome vectors (omitted, present-match, present-mismatch): a missing key never equals,
    // IfExists skips the test, and Null:true asserts the key is absent.
    private static readonly Dictionary<string, (string, string, string)> Expected = new()
    {
        ["StringEquals"] = (Denied, Allowed, Denied),
        ["StringEqualsIfExists"] = (Allowed, Allowed, Denied),
        ["Null"] = (Allowed, Denied, Denied),
    };

    /// <summary>
    /// StringEquals, StringEqualsIfExists and Null on aws:RequestTag/env give pairwise distinct TagUser
    /// verdicts over (env omitted, env=prod, env=dev); an omitted key denies only StringEquals, and every
    /// denied call is shown via ListUserTags to have applied nothing. Reference:
    /// https://docs.aws.amazon.com/IAM/latest/UserGuide/reference_policies_elements_condition_operators.html
    /// </summary>
    [Test]
    [DisplayName("iam.iam-eval-deep-iam-1-omitted-request-tag-operators-diverge-denied")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var account = (await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;

        var targets = new Dictionary<string, string>();

        foreach (var (op, _) in Operators)
        {
            var name = FidelityContext.UniqueName("sim2real-behav-omit-tgt-");
            await iam.CreateUserAsync(new CreateUserRequest { UserName = name });
            ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = name }));
            targets[op] = name;
        }

        var arn = targets.ToDictionary(pair => pair.Key, pair => $"arn:aws:iam::{account}:user/{pair.Value}");

        var caller = FidelityContext.UniqueName("sim2real-behav-omit-caller-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = caller, Tags = [new IamTag { Key = "sim2real", Value = Check }] });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = caller }));
        var callerArn = $"arn:aws:iam::{account}:user/{caller}";

        var statements = Operators.Select(pair => (JsonNode?)new JsonObject
        {
            ["Sid"] = $"Tag{pair.Key.Replace("If", "", StringComparison.Ordinal)}",
            ["Effect"] = "Allow",
            ["Action"] = "iam:TagUser",
            ["Resource"] = arn[pair.Key],
            ["Condition"] = pair.Value?.DeepClone(),
        }).ToList();
        statements.Add(new JsonObject
        {
            ["Sid"] = "ReadBack",
            ["Effect"] = "Allow",
            ["Action"] = "iam:ListUserTags",
            ["Resource"] = ToJson(arn.Values.ToList()),
        });
        await iam.PutUserPolicyAsync(new PutUserPolicyRequest
        {
            UserName = caller,
            PolicyName = Policy,
            PolicyDocument = Dumps(new JsonObject { ["Version"] = "2012-10-17", ["Statement"] = ToJson(statements) }),
        });
        ctx.OnCleanup(() => iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = caller, PolicyName = Policy }));

        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = caller })).AccessKey;
        ctx.OnCleanup(() => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = caller, AccessKeyId = key.AccessKeyId }));
        var me = ctx.IamClient(credentials: new BasicAWSCredentials(key.AccessKeyId, key.SecretAccessKey));

        // Propagation barrier from the same document: the unconditioned read-back on every target.
        foreach (var (op, _) in Operators)
        {
            await StreakOk(() => Outcome(() => TagsOf(me, targets[op])), $"the minted user's ListUserTags grant on the {op} target is effective");
        }

        var observed = new Dictionary<string, List<string>>();

        foreach (var (op, target) in targets)
        {
            List<string> vector = [];
            var applied = new JsonObject();

            foreach (var (probe, kv) in Probes)
            {
                var want = new[] { Expected[op].Item1, Expected[op].Item2, Expected[op].Item3 }[vector.Count];
                var got = await Outcome(() => me.TagUserAsync(new TagUserRequest
                {
                    UserName = target,
                    Tags = kv!.AsObject().Select(x => new IamTag { Key = x.Key, Value = x.Value!.GetValue<string>() }).ToList(),
                }));

                if (got == ("OK", null))
                {
                    vector.Add(Allowed);
                    applied = JsonMerge(applied, kv);
                    var visible = applied;
                    await Poll(
                        () => TagsOf(me, target),
                        t => Py.Equal(t, visible),
                        timeoutS: 30,
                        intervalS: 2,
                        description: $"{op}/{probe}: the allowed TagUser is visible via ListUserTags");
                }
                else
                {
                    vector.Add(Denied);
                    var (code, message) = got;
                    Ensure(code == "AccessDenied", $"{op}/{probe}: a refused TagUser must be exactly AccessDenied; got {Py.Repr(got)}");
                    var expected = WithAuthorizationDetails(
                        $"User: {callerArn} is not authorized to perform: iam:TagUser on resource: user {target} because no identity-based policy allows the iam:TagUser action",
                        message);
                    Ensure(message == expected, $"{op}/{probe}: denial must be for lack of an applicable allow; got {Py.Repr(message)}");
                    var now = await TagsOf(me, target);
                    Ensure(
                        Py.Equal(now, applied),
                        $"{op}/{probe}: a denied TagUser must apply nothing; expected {Py.Repr(applied)}, ListUserTags shows {Py.Repr(now)}");
                }

                Ensure(vector[^1] == want, $"{op} with the {Py.Repr(probe)} probe ({Py.Repr(kv)}) must be {want}; it was {vector[^1]} ({Py.Repr(got)})");
            }

            observed[op] = vector;
        }

        // The omitted-key case alone separates StringEquals from both others...
        var omitted = observed.ToDictionary(pair => pair.Key, pair => pair.Value[0]);
        Ensure(
            omitted["StringEquals"] == Denied && omitted["StringEqualsIfExists"] == Allowed && omitted["Null"] == Allowed,
            $"omitted-key outcomes diverged wrongly: {Py.Repr(omitted)}");
        // ...and across all three probes the three operators are pairwise distinct.
        Ensure(observed.Values.Select(vector => string.Join(",", vector)).ToHashSet().Count == 3, $"the three operators' outcome vectors must be pairwise distinct; got {Py.Repr(observed)}");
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
    /// IAM's access-denied text: `base` followed by a pointer to the per-request authorization id, the one
    /// opaque token read back from the message; the console link names us-east-1.
    /// </summary>
    private static string WithAuthorizationDetails(string baseValue, string? message)
    {
        var region = "us-east-1";
        var marker = "authorization id: ";
        var authId = !string.IsNullOrEmpty(message) && message!.Contains(marker, StringComparison.Ordinal) ? Py.RSplit(message, marker, 1)[^1] : "<absent>";
        return $"{baseValue}. Go to https://{region}.console.aws.amazon.com/iam/home?region={region}#/authorization-details/{authId} for complete details, or call the GetRequestAuthorizationDetails API with the following authorization id: {authId}";
    }

    /// <summary>
    /// The user's full tag map (paginated); only credential-propagation codes are retried.
    /// </summary>
    private static async Task<JsonNode?> TagsOf(AmazonIdentityManagementServiceClient client, string user, int settleS = 60)
    {
        var deadline = FidelityTime.Monotonic() + settleS;

        while (true)
        {
            try
            {
                JsonNode? outValue = new JsonObject();

                await foreach (var page in client.Paginators.ListUserTags(new ListUserTagsRequest { UserName = user }).Responses)
                {
                    foreach (var t in (page.Tags ?? []))
                    {
                        outValue![t.Key] = t.Value;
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
}
