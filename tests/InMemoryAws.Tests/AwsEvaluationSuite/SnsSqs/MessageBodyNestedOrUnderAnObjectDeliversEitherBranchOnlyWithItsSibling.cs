// Translated from behavioral/sns__sqs/check_message_body_nested_or_under_an_object_delivers_either_branch_only_with_its_sibling.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.message-body-nested-or-under-an-object-delivers-either-branch-only-with-its-sibling</summary>
[Category("AwsEvaluationSuite")]
public sealed class MessageBodyNestedOrUnderAnObjectDeliversEitherBranchOnlyWithItsSibling
{
    private const string Check = "message-body-nested-or-under-an-object-delivers-either-branch-only-with-its-sibling";

    private static JsonObject Policy() => new()
    {
        ["order"] = new JsonObject
        {
            ["status"] = new JsonArray("paid"),
            ["$or"] = new JsonArray(
                new JsonObject { ["channel"] = new JsonArray("web") },
                new JsonObject { ["total"] = new JsonArray(new JsonObject { ["numeric"] = new JsonArray(">=", 100) }) }),
        },
    };

    private static JsonObject Order(string status, string channel, int total) =>
        new() { ["status"] = status, ["channel"] = channel, ["total"] = total };

    private static readonly (string Case, Func<JsonObject> Body, bool Delivers)[] Cases =
    [
        ("web-branch", () => new() { ["order"] = Order("paid", "web", 20) }, true),
        ("total-branch", () => new() { ["order"] = Order("paid", "store", 150) }, true),
        ("both-branches", () => new() { ["order"] = Order("paid", "web", 300) }, true),
        ("no-branch", () => new() { ["order"] = Order("paid", "store", 20) }, false),
        ("sibling-fails", () => new() { ["order"] = Order("refunded", "web", 500) }, false),
        ("branch-key-outside-object", () => new() { ["channel"] = "web", ["order"] = Order("paid", "store", 5) }, false),
    ];

    /// <summary>
    /// Under FilterPolicyScope=MessageBody, an <c>$or</c> nested inside an object ANDs with its sibling key:
    /// a body matching either branch with the sibling delivers, and one missing the sibling, matching
    /// no branch, or carrying the branch key outside that object is withheld.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.message-body-nested-or-under-an-object-delivers-either-branch-only-with-its-sibling")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;

        var topicArn = (await sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = FidelityContext.UniqueName("sim2real-xsvc-orbody-"), Tags = [new() { Key = "sim2real", Value = Check }],
        })).TopicArn;
        ctx.OnCleanup(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = topicArn }));

        var (filteredUrl, filteredArn) = await CreateQueue(ctx, "sim2real-xsvc-orbody-filtered-", Check, topicArn);
        var (twinUrl, twinArn) = await CreateQueue(ctx, "sim2real-xsvc-orbody-all-", Check, topicArn);

        var filteredSub = await Subscribe(ctx, topicArn, filteredArn, new()
        {
            ["RawMessageDelivery"] = "true", ["FilterPolicyScope"] = "MessageBody", ["FilterPolicy"] = Policy().ToJsonString(),
        });
        await Subscribe(ctx, topicArn, twinArn, new() { ["RawMessageDelivery"] = "true" });

        var attrs = (await sns.GetSubscriptionAttributesAsync(new GetSubscriptionAttributesRequest { SubscriptionArn = filteredSub })).Attributes;
        Ensure(attrs.GetValueOrDefault("FilterPolicyScope") == "MessageBody",
            $"the subscription must keep FilterPolicyScope=MessageBody, got {Py.Repr(attrs.GetValueOrDefault("FilterPolicyScope"))}");
        Ensure(JsonNode.DeepEquals(JsonNode.Parse(attrs["FilterPolicy"]), Policy()),
            $"the nested $or policy must be stored as sent, got {Py.Repr(attrs["FilterPolicy"])}");

        // A matching probe is republished until it arrives, so the filtered path is known live.
        var live = false;
        for (var i = 0; i < 10 && !live; i++)
        {
            await sns.PublishAsync(new PublishRequest
            {
                TopicArn = topicArn,
                Message = new JsonObject { ["case"] = "probe", ["order"] = new JsonObject { ["status"] = "paid", ["channel"] = "web" } }.ToJsonString(),
            });
            live = (await Drain(ctx, filteredUrl)).Concat(await Drain(ctx, filteredUrl)).Any(b => CaseOf(b) == "probe");
        }

        Ensure(live, "a body matching the policy never reached the filtered queue");

        foreach (var (@case, body, _) in Cases)
        {
            var message = body();
            message["case"] = @case;
            await sns.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = message.ToJsonString() });
        }

        var all = Cases.Select(c => c.Case).ToHashSet();
        var (latency, twinSeen) = await CollectUntil(ctx, twinUrl, all, 120.0);
        Ensure(all.IsSubsetOf(twinSeen), $"the unfiltered queue must receive every body, got {Py.Repr(Sorted(twinSeen))}");

        var want = Cases.Where(c => c.Delivers).Select(c => c.Case).ToHashSet();
        var (_, seen) = await CollectUntil(ctx, filteredUrl, want, 120.0);
        var hold = FidelityTime.StartNew();
        while (hold.Elapsed < TimeSpan.FromSeconds(Math.Max(10.0, 3 * latency)))
        {
            seen.UnionWith((await Drain(ctx, filteredUrl)).Select(CaseOf));
        }

        seen.Remove("probe");

        Ensure(seen.SetEquals(want), $"the filtered queue must receive exactly {Py.Repr(Sorted(want))}; got {Py.Repr(Sorted(seen))}");
        var withheld = Cases.Where(c => !c.Delivers).Select(c => c.Case).ToHashSet();
        Ensure(!seen.Overlaps(withheld), $"bodies the policy rejects were delivered: {Py.Repr(Sorted(seen.Intersect(withheld)))}");
    }

    private static List<string> Sorted(IEnumerable<string> items) => items.Order(StringComparer.Ordinal).ToList();

    private static string CaseOf(JsonObject body) => body["case"] is JsonValue v ? v.GetValue<string>() : "";

    /// <summary>Receive and delete whatever is waiting; each raw body parsed as JSON.</summary>
    private static async Task<List<JsonObject>> Drain(FidelityContext ctx, string url) =>
        (await ReceiveAndDelete(ctx, url, waitSeconds: 1)).Select(m => JsonNode.Parse(m.Body)!.AsObject()).ToList();

    /// <summary>Seconds until every marker in <paramref name="want"/> has arrived, and every marker seen meanwhile.</summary>
    private static async Task<(double, HashSet<string>)> CollectUntil(FidelityContext ctx, string url, HashSet<string> want, double budgetS)
    {
        var start = FidelityTime.StartNew();
        var seen = new HashSet<string>();
        while (!want.IsSubsetOf(seen))
        {
            Ensure(start.Elapsed.TotalSeconds <= budgetS,
                $"after {budgetS}s the queue had {Py.Repr(Sorted(seen))}; still missing {Py.Repr(Sorted(want.Except(seen)))}");
            seen.UnionWith((await Drain(ctx, url)).Select(CaseOf));
        }

        return (start.Elapsed.TotalSeconds, seen);
    }
}
