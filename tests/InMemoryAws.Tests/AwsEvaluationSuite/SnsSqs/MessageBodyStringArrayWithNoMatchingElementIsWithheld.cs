// Translated from behavioral/sns__sqs/check_message_body_string_array_with_no_matching_element_is_withheld.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.message-body-string-array-with-no-matching-element-is-withheld</summary>
[Category("AwsEvaluationSuite")]
public sealed class MessageBodyStringArrayWithNoMatchingElementIsWithheld
{
    private const string Check = "message-body-string-array-with-no-matching-element-is-withheld";

    private static readonly (string Kind, Func<JsonNode> Labels)[] Delivered =
    [
        ("array-holds-match", () => new JsonArray("low", "urgent", "billing")),
        ("scalar-match", () => "urgent"),
    ];

    private static readonly (string Kind, Func<JsonNode> Labels)[] Withheld =
    [
        ("array-without-match", () => new JsonArray("low", "billing")),
        ("empty-array", () => new JsonArray()),
        ("array-case-differs", () => new JsonArray("Urgent", "URGENT")),
        ("array-element-prefixed", () => new JsonArray("urgently", "non-urgent")),
    ];

    /// <summary>
    /// Under FilterPolicyScope=MessageBody, a body array of strings matches when any one element
    /// equals the policy value: an array with no equal element, an empty array, a case variant or a
    /// longer string is withheld, while the array holding the value and the scalar value deliver.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.message-body-string-array-with-no-matching-element-is-withheld")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;

        var topicArn = (await sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = FidelityContext.UniqueName("sim2real-xsvc-arrbody-"), Tags = [new() { Key = "sim2real", Value = Check }],
        })).TopicArn;
        ctx.OnCleanup(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = topicArn }));

        var filtered = await SubscribedQueue(ctx, topicArn, "filtered", new()
        {
            ["FilterPolicyScope"] = "MessageBody", ["FilterPolicy"] = new JsonObject { ["labels"] = new JsonArray("urgent") }.ToJsonString(),
        });
        var everything = await SubscribedQueue(ctx, topicArn, "all", []);

        // A matching body is republished until it lands, so the filtered path is known live.
        var live = false;
        for (var i = 0; i < 10 && !live; i++)
        {
            await sns.PublishAsync(new PublishRequest
            {
                TopicArn = topicArn, Message = new JsonObject { ["kind"] = "warmup", ["labels"] = new JsonArray("urgent") }.ToJsonString(),
            });
            live = (await LabelsReceived(ctx, filtered)).Concat(await LabelsReceived(ctx, filtered)).Contains("warmup");
        }

        Ensure(live, "a body whose array holds the policy value never reached the filtered queue");

        foreach (var (kind, labels) in Delivered.Concat(Withheld))
        {
            await sns.PublishAsync(new PublishRequest
            {
                TopicArn = topicArn, Message = new JsonObject { ["labels"] = labels(), ["kind"] = kind }.ToJsonString(),
            });
        }

        var delivered = Delivered.Select(d => d.Kind).ToHashSet();
        var withheld = Withheld.Select(w => w.Kind).ToHashSet();
        var every = delivered.Union(withheld).ToHashSet();
        var (latency, unfiltered) = await GatherKinds(ctx, everything, every, 120.0);
        Ensure(every.IsSubsetOf(unfiltered), $"the unfiltered queue must receive every body, got {Py.Repr(SortedSet(unfiltered))}");

        var (_, got) = await GatherKinds(ctx, filtered, delivered, 120.0);
        var hold = FidelityTime.StartNew();
        while (hold.Elapsed < TimeSpan.FromSeconds(Math.Max(10.0, 3 * latency)))
        {
            got.UnionWith(await LabelsReceived(ctx, filtered));
        }

        got.Remove("warmup");

        var leaked = SortedSet(got.Intersect(withheld));
        Ensure(leaked.Count == 0, $"bodies whose labels hold no element equal to 'urgent' were delivered: {Py.Repr(leaked)}");
        Ensure(got.SetEquals(delivered), $"the filtered queue must receive exactly {Py.Repr(SortedSet(delivered))}; got {Py.Repr(SortedSet(got))}");
    }

    /// <summary>Create a queue only this topic may send to, subscribe it raw, and return its URL.</summary>
    private static async Task<string> SubscribedQueue(FidelityContext ctx, string topicArn, string label, Dictionary<string, string> attributes)
    {
        var (url, arn) = await CreateQueue(ctx, $"sim2real-xsvc-arrbody-{label}-", Check, topicArn);
        var attrs = new Dictionary<string, string> { ["RawMessageDelivery"] = "true" };
        foreach (var (k, v) in attributes)
        {
            attrs[k] = v;
        }

        await Subscribe(ctx, topicArn, arn, attrs);
        return url;
    }

    /// <summary>The <c>kind</c> of each waiting body, deleting what it reads.</summary>
    private static async Task<List<string>> LabelsReceived(FidelityContext ctx, string url) =>
        (await ReceiveAndDelete(ctx, url, waitSeconds: 1))
        .Select(m => JsonNode.Parse(m.Body)!["kind"] is JsonValue v ? v.GetValue<string>() : "").ToList();

    /// <summary>Read until every kind in <paramref name="expected"/> arrived; the seconds it took and all kinds seen.</summary>
    private static async Task<(double, HashSet<string>)> GatherKinds(FidelityContext ctx, string url, HashSet<string> expected, double budgetS)
    {
        var began = FidelityTime.StartNew();
        var kinds = new HashSet<string>();
        while (!expected.IsSubsetOf(kinds))
        {
            Ensure(began.Elapsed.TotalSeconds <= budgetS,
                $"in {budgetS}s the queue received {Py.Repr(SortedSet(kinds))}, lacking {Py.Repr(SortedSet(expected.Except(kinds)))}");
            kinds.UnionWith(await LabelsReceived(ctx, url));
        }

        return (began.Elapsed.TotalSeconds, kinds);
    }
}
