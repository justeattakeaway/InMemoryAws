// Translated from behavioral/iam/check_unqualified_operator_on_multivalued_key_never_matches.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SQS;
using Amazon.SQS.Model;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.unqualified-operator-on-multivalued-key-never-matches</summary>
[Category("AwsEvaluationSuite")]
public sealed class UnqualifiedOperatorOnMultivaluedKeyNeverMatches
{
    private const string Check = "unqualified-operator-on-multivalued-key-never-matches";

    private const string Session = "sim2real-behav-tagkeys";
    private const int PaceS = 2;
    private const double PollS = 180.0;
    private const int Streak = 3;
    private static readonly HashSet<string> Propagation = new() { "InvalidClientTokenId", "SignatureDoesNotMatch" };
    private static readonly string[] Sentinels = ["sqs:ListQueueTags", "sqs:GetQueueAttributes"];

    // Each variant: the identity policy's TagQueue statements, the tag keys TagQueue sends, and the
    // decision AWS makes. Variants sharing a policy run under one PutRolePolicy.
    private static readonly JsonNode? AllowTag = new JsonObject { ["Effect"] = "Allow", ["Action"] = "sqs:TagQueue", ["Resource"] = "*" };
    private static readonly List<JsonNode?> PolicyEquals = 
    [
        JsonMerge(AllowTag, new JsonObject { ["Condition"] = new JsonObject { ["StringEquals"] = new JsonObject { ["aws:TagKeys"] = "team" } } }),
    ];
    private static readonly List<JsonNode?> PolicyLike = 
    [
        JsonMerge(AllowTag, new JsonObject { ["Condition"] = new JsonObject { ["StringLike"] = new JsonObject { ["aws:TagKeys"] = "te*" } } }),
    ];
    private static readonly List<JsonNode?> PolicyNotEquals = 
    [
        AllowTag?.DeepClone(),
        new JsonObject
        {
            ["Effect"] = "Deny",
            ["Action"] = "sqs:TagQueue",
            ["Resource"] = "*",
            ["Condition"] = new JsonObject { ["StringNotEquals"] = new JsonObject { ["aws:TagKeys"] = "team" } },
        },
    ];
    private static readonly List<JsonNode?> PolicyAnyNotEquals = 
    [
        AllowTag?.DeepClone(),
        new JsonObject
        {
            ["Effect"] = "Deny",
            ["Action"] = "sqs:TagQueue",
            ["Resource"] = "*",
            ["Condition"] = new JsonObject { ["ForAnyValue:StringNotEquals"] = new JsonObject { ["aws:TagKeys"] = "team" } },
        },
    ];
    private static readonly List<JsonNode?> PolicyAnyEquals = 
    [
        JsonMerge(
            AllowTag,
            new JsonObject { ["Condition"] = new JsonObject { ["ForAnyValue:StringEquals"] = new JsonObject { ["aws:TagKeys"] = "team" } } }),
    ];

    // (variant, statements, tag keys sent, expected: "allowed" | "implicit" | "explicit")
    private static readonly List<(string, List<JsonNode?>, List<string>, string)> Variants = 
    [
        ("a", PolicyEquals, new List<string> { "team" }, "implicit"),
        ("b", PolicyEquals, new List<string> { "team", "env" }, "implicit"),
        ("c", PolicyLike, new List<string> { "team" }, "implicit"),
        ("d", PolicyNotEquals, new List<string> { "env" }, "allowed"),
        ("e", PolicyNotEquals, new List<string> { "team", "env" }, "allowed"),
        ("h", PolicyAnyNotEquals, new List<string> { "env" }, "explicit"),
        ("g", PolicyAnyEquals, new List<string> { "env" }, "implicit"),
        ("f", PolicyAnyEquals, new List<string> { "team" }, "allowed"),
    ];

    /// <summary>
    /// StringEquals, StringLike and StringNotEquals on the multivalued key aws:TagKeys without a set
    /// qualifier never match sqs:TagQueue's tag keys, so the Allow refuses and the Deny does not bite;
    /// ForAnyValue controls match, and every outcome is read back from the queue's tags. Reference:
    /// https://docs.aws.amazon.com/IAM/latest/UserGuide/reference_policies_condition-single-vs-multi-valued-context-keys.html
    /// </summary>
    [Test]
    [DisplayName("iam.unqualified-operator-on-multivalued-key-never-matches")]
    [KnownFidelityGap(FidelityGap.IamEnforcement, "SQS does not apply the caller's IAM policies: a session reads and tags a queue its role's policy does not cover")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var account = (await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;
        var region = ctx.Region;
        var sqs = ctx.Sqs;
        var iam = ctx.Iam;

        var queueName = FidelityContext.UniqueName("sim2real-behav-tagkeys-");
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = queueName,
            Tags = new Dictionary<string, string> { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }), "AWS.SimpleQueueService.NonExistentQueue"));
        var queueArn = $"arn:aws:sqs:{region}:{account}:{queueName}";
        // pacing between mutating calls
        await FidelityTime.Delay(TimeSpan.FromSeconds(PaceS));

        var (roleName, roleArn) = await CreateRole(ctx, account);
        var policyName = "sim2real-behav-tagkeys-policy";
        ctx.OnCleanup(Teardown(
            () => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = roleName, PolicyName = policyName }),
            "NoSuchEntity"));
        var callerArn = $"arn:aws:sts::{account}:assumed-role/{roleName}/{Session}";

        AmazonSQSClient? restricted = null;
        List<JsonNode?>? current = null;
        var flip = 0;
        var on = "";
        var off = "";
        var expectedTags = new Dictionary<string, string> { ["sim2real"] = Check };
        var observed = new Dictionary<string, (string, string?)>();

        foreach (var (variant, statements, keys, decision) in Variants)
        {
            if (statements != current)
            {
                // pacing between mutating calls
                await FidelityTime.Delay(TimeSpan.FromSeconds(PaceS));
                (on, off) = (Sentinels[flip % 2], Sentinels[(flip + 1) % 2]);
                flip += 1;
                JsonNode? doc = new JsonObject
                {
                    ["Version"] = "2012-10-17",
                    ["Statement"] = JsonList([.. statements!, new JsonObject { ["Effect"] = "Allow", ["Action"] = on, ["Resource"] = queueArn }]),
                };
                await iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = roleName, PolicyName = policyName, PolicyDocument = Dumps(doc) });
                current = statements;

                restricted ??= ctx.Client(credentials: await Assume(ctx, roleArn));
            }

            // Before every TagQueue, also the second under one policy: a stale replica can answer for
            // the previous version after a first success.
            await AwaitPolicy(ctx, restricted!, url, on, off);
            var sent = keys.ToDictionary(k => k, k => $"v-{variant}");
            Func<Task<TagQueueResponse>> tag = () => restricted!.TagQueueAsync(new TagQueueRequest { QueueUrl = url, Tags = sent });
            // A replica behind the sentinels can still refuse an allowed call: retry AccessDenied there
            // (bounded); a refusal that outlasts the window is what gets asserted.
            observed[variant] = decision == "allowed" ? await UntilAllowed(ctx, tag) : await Outcome(ctx, tag);

            if (observed[variant] == ("OK", null))
            {
                foreach (var (k, v) in sent)
                {
                    expectedTags[k] = v;
                }
            }

            // Read back after each call: an allowed call's tags are listed, a refused call's are not.
            await AwaitTags(ctx, sqs, url, expectedTags, $"the queue's tags after variant {variant}");
        }

        foreach (var (variant, _, keys, decision) in Variants)
        {
            (string, string?) want;
            if (decision == "allowed")
            {
                want = ("OK", null);
            }
            else
            {
                want = ("AccessDenied", DeniedMessage(callerArn, queueArn, decision));
            }

            Ensure(
                observed[variant] == want,
                $"variant {variant} (tag keys {Py.Repr(keys)}): expected {Py.Repr(want)}, got {Py.Repr(observed[variant])}; every variant: {Py.Repr(observed)}");
        }

        // Effect absent, by contrast with the last allowed write: the tags listed are exactly those
        // the allowed variants sent.
        var wantTags = new Dictionary<string, string> { ["sim2real"] = Check };

        foreach (var (variant, _, keys, decision) in Variants)
        {
            if (decision == "allowed")
            {
                foreach (var k in keys)
                {
                    wantTags[k] = $"v-{variant}";
                };
            }
        }

        var final = await TagsOf(sqs, url);
        Ensure(Py.Equal(final, wantTags), $"the queue must carry exactly {Py.Repr(wantTags)}, got {Py.Repr(final)}");
    }

    /// <summary>
    /// The exact AccessDenied message real SQS returns for TagQueue refused by the identity policy: no
    /// statement allows it, or a Deny statement matches.
    /// </summary>
    private static string? DeniedMessage(string callerArn, string queueArn, string decision)
    {
        var baseValue = $"User: {callerArn} is not authorized to perform: sqs:tagqueue on resource: {queueArn} ";

        if (decision == "explicit")
        {
            return baseValue + "with an explicit deny in an identity-based policy";
        }

        return baseValue + "because no identity-based policy allows the sqs:tagqueue action";
    }

    /// <summary>
    /// A poll's timeout: cap_s, bounded by the runner's remaining time less 5 s so the poll fails with its
    /// own message.
    /// </summary>
    private static double BudgetS(FidelityContext ctx, double capS)
    {
        double? left = ctx.TimeLeftSeconds;
        return left is null ? capS : Math.Max(1.0, Math.Min(capS, left!.Value - 5.0));
    }

    /// <summary>
    /// True when the runner's remaining time, not the wait's own deadline, ended a capped wait.
    /// </summary>
    private static bool BudgetSpent(FidelityContext ctx)
    {
        double? left = ctx.TimeLeftSeconds;
        return left is not null && left <= 6.0;
    }

    /// <summary>
    /// ("OK", None) on success, else (error code, error message). Only credential-propagation codes are
    /// retried (bounded by the run budget); every other code is returned on first sight.
    /// </summary>
    private static async Task<(string, string?)> Outcome(FidelityContext ctx, Func<Task> fn, double settleS = 60.0)
    {
        var deadline = FidelityTime.Monotonic() + BudgetS(ctx, settleS);

        while (true)
        {
            try
            {
                await fn();
            }
            catch (AmazonServiceException exc)
            {
                var err = exc;

                if (Propagation.Contains(err.ErrorCode))
                {
                    if (FidelityTime.Monotonic() < deadline)
                    {
                        await FidelityTime.Delay(TimeSpan.FromSeconds(2));
                        continue;
                    }

                    if (BudgetSpent(ctx))
                    {
                        throw new FidelityAssertionException("fresh credentials: the run budget ended first; not graded", exc);
                    }
                }

                return (err.ErrorCode, err.Message);
            }

            return ("OK", null);
        }
    }

    /// <summary>
    /// _outcome(fn), retrying AccessDenied every 2 s until it succeeds or cap_s passes.
    /// </summary>
    private static async Task<(string, string?)> UntilAllowed<T>(FidelityContext ctx, Func<Task<T>> fn, double capS = 60.0)
    {
        var deadline = FidelityTime.Monotonic() + BudgetS(ctx, capS);

        while (true)
        {
            var got = await Outcome(ctx, fn);

            if (got.Item1 != "AccessDenied" || FidelityTime.Monotonic() >= deadline)
            {
                if (got.Item1 == "AccessDenied" && BudgetSpent(ctx))
                {
                    throw Fail("an allowed TagQueue: the run budget ended first; not graded");
                }

                return got;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(PaceS));
        }
    }

    private static async Task<T> Poll<T, T2>(FidelityContext ctx, Func<Task<T>> probe, Func<T, bool> predicate, T2 description)
    {
        var deadline = FidelityTime.Monotonic() + BudgetS(ctx, PollS);
        var last = await probe();

        while (!predicate(last))
        {
            if (FidelityTime.Monotonic() >= deadline)
            {
                if (BudgetSpent(ctx))
                {
                    throw Fail($"{Py.Str(description)}: the run budget ended first; not graded");
                }

                throw Fail($"{Py.Str(description)} not reached within {PollS}s; last observation {Py.Repr(last)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
            last = await probe();
        }

        return last;
    }

    /// <summary>
    /// Wait until the new policy version is in effect: its sentinel action is allowed and the previous
    /// version's sentinel is refused, several times in a row. The sentinels are reads on the queue that no
    /// asserted outcome depends on.
    /// </summary>
    private static async Task AwaitPolicy(FidelityContext ctx, AmazonSQSClient client, string url, string on, string off)
    {
        var calls = new Dictionary<string, Func<Task>>
        {
            ["sqs:ListQueueTags"] = () => client.ListQueueTagsAsync(new ListQueueTagsRequest { QueueUrl = url }),
            ["sqs:GetQueueAttributes"] = () => client.GetQueueAttributesAsync(new GetQueueAttributesRequest
            {
                QueueUrl = url,
                AttributeNames = ["QueueArn"],
            }),
        };
        var run = new Dictionary<string, int> { ["n"] = 0 };

        async Task<int> Step()
        {
            var ok = await Outcome(ctx, calls[on]) == ("OK", null) && (await Outcome(ctx, calls[off])).Item1 == "AccessDenied";
            run["n"] = ok ? run["n"] + 1 : 0;
            return run["n"];
        }

        await Poll(ctx, Step, n => n >= Streak, $"the policy granting {on} and not {off} in effect");
    }

    private static async Task<Dictionary<string, string>> TagsOf(AmazonSQSClient client, string url)
    {
        return ((await client.ListQueueTagsAsync(new ListQueueTagsRequest { QueueUrl = url })).Tags ?? []);
    }

    /// <summary>
    /// Bounded read-after-write poll toward the exact expected tag map.
    /// </summary>
    private static async Task<Dictionary<string, string>> AwaitTags(FidelityContext ctx, AmazonSQSClient client, string url, Dictionary<string, string> expected, string what)
    {
        return await Poll(ctx, () => TagsOf(client, url), t => Py.Equal(t, expected), what);
    }

    private static async Task<(string, string)> CreateRole(FidelityContext ctx, string account)
    {
        var iam = ctx.Iam;
        var name = FidelityContext.UniqueName("sim2real-behav-tagkeys-role-");
        JsonNode? trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{Py.Str(account)}:root" },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        var role = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = name,
            AssumeRolePolicyDocument = Dumps(trust),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role;
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = name }), "NoSuchEntity"));
        return (name, role.Arn);
    }

    private static async Task<AWSCredentials> Assume(FidelityContext ctx, string roleArn, double intervalS = 2.0)
    {
        var sts = ctx.Sts;
        var deadline = FidelityTime.Monotonic() + BudgetS(ctx, 90.0);

        Credentials c = default!;
        while (true)
        {
            try
            {
                c = (await sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = Session })).Credentials;
                break;
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "AccessDenied")
                {
                    throw;
                }

                if (FidelityTime.Monotonic() > deadline)
                {
                    if (BudgetSpent(ctx))
                    {
                        throw new FidelityAssertionException($"role {roleArn}: the run budget ended first; not graded", exc);
                    }

                    throw new FidelityAssertionException($"role {roleArn} was never assumable", exc);
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            }
        }

        return c;
    }

    private static Func<Task> Teardown(Func<Task> undo, params string[] notFound)
    {
        async Task RunUndo()
        {
            // pacing between mutating calls
            await FidelityTime.Delay(TimeSpan.FromSeconds(PaceS));

            try
            {
                await undo();
            }
            catch (AmazonServiceException exc)
            {
                if (notFound.Contains(exc.ErrorCode))
                {
                    return;
                }

                throw;
            }
        }

        return RunUndo;
    }
}
