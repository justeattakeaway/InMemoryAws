// Translated from behavioral/sns__sqs/check_or_with_a_single_branch_is_refused_and_two_branches_deliver_either.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using SnsMessageAttributeValue = Amazon.SimpleNotificationService.Model.MessageAttributeValue;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.or-with-a-single-branch-is-refused-and-two-branches-deliver-either</summary>
[Category("AwsEvaluationSuite")]
public sealed class OrWithASingleBranchIsRefusedAndTwoBranchesDeliverEither
{
    private const string Check = "or-with-a-single-branch-is-refused-and-two-branches-deliver-either";

    // An `$or` holding one object is no OR relationship; two objects are the legal neighbour.
    // json.dumps(_ONE_BRANCH, separators=(",", ":"))
    private const string OneBranch = """{"$or":[{"tier":["gold"]}]}""";

    private const string TwoBranches = """{"$or": [{"tier": ["gold"]}, {"zone": ["north"]}]}""";

    // label -> (tier, zone, must the two-branch policy deliver it); null omits the attribute
    private static readonly (string Label, string? Tier, string? Zone, bool Delivered)[] Cases =
    [
        ("tier-only", "gold", null, true),
        ("zone-only", null, "north", true),
        ("both", "gold", "north", true),
        ("neither", "silver", "south", false),
        ("bare", null, null, false),
    ];

    /// <summary>
    /// Subscribe refuses an attribute policy whose <c>$or</c> holds a single object and creates no
    /// subscription; the same <c>$or</c> with two objects is accepted and delivers a publish matching
    /// either branch, withholding one matching neither.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.or-with-a-single-branch-is-refused-and-two-branches-deliver-either")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var topicArn = await CreateTopic(ctx, "sim2real-xsvc-or1-", Check);

        var (filteredUrl, filteredArn) = await CreateQueue(ctx, "sim2real-xsvc-or1-f-", Check, topicArn);
        var (everyUrl, everyArn) = await CreateQueue(ctx, "sim2real-xsvc-or1-a-", Check, topicArn);

        var got = await Refusal(() => sns.SubscribeAsync(new SubscribeRequest
        {
            TopicArn = topicArn, Protocol = "sqs", Endpoint = filteredArn, ReturnSubscriptionArn = true,
            Attributes = new() { ["RawMessageDelivery"] = "true", ["FilterPolicy"] = OneBranch },
        }));
        // The parser reports where the single-object array closes: the policy's last character.
        var wantMsg = "Invalid parameter: Attributes Reason: FilterPolicy: There must have at least 2 " +
            $"Objects in $or relationship.\n at [Source: (String)\"{OneBranch}\"; line: 1, " +
            $"column: {OneBranch.Length}]";
        Ensure(got == ("InvalidParameter", wantMsg), $"a one-object $or was answered {Py.Repr(got)}");
        var endpoints = await SubscribedEndpoints(sns, topicArn);
        Ensure(!endpoints.Contains(filteredArn),
            $"the refused Subscribe still left a subscription for its queue: {endpoints.Count} listed");

        var sub = await Subscribe(ctx, topicArn, filteredArn, new() { ["RawMessageDelivery"] = "true", ["FilterPolicy"] = TwoBranches });
        await Subscribe(ctx, topicArn, everyArn, new() { ["RawMessageDelivery"] = "true" });
        var stored = (await sns.GetSubscriptionAttributesAsync(new GetSubscriptionAttributesRequest { SubscriptionArn = sub })).Attributes;
        Ensure(JsonNode.DeepEquals(JsonNode.Parse(stored["FilterPolicy"]), JsonNode.Parse(TwoBranches)),
            $"the subscription stored FilterPolicy {Py.Repr(stored["FilterPolicy"])}");

        await UntilLive(ctx, filteredUrl, attempt => Publish(sns, topicArn, $"warm-{attempt}", "gold", null));

        // The same listing now reports both accepted subscriptions, so the earlier absence was real.
        var listed = await SubscribedEndpoints(sns, topicArn);
        Ensure(listed.Order(StringComparer.Ordinal).SequenceEqual(new[] { filteredArn, everyArn }.Order(StringComparer.Ordinal)),
            $"after two accepted Subscribe calls the topic lists {listed.Count} subscriptions; " +
            $"filtered queue listed: {Py.Repr(listed.Contains(filteredArn))}, " +
            $"unfiltered queue listed: {Py.Repr(listed.Contains(everyArn))}");

        var start = FidelityTime.StartNew();
        foreach (var (label, tier, zone, _) in Cases)
        {
            await Publish(sns, topicArn, label, tier, zone);
        }

        var labels = Cases.Select(c => c.Label).ToList();
        var (every, filtered) = await EveryAndFiltered(ctx, start, everyUrl, filteredUrl, labels);

        var want = Cases.Where(c => c.Delivered).Select(c => c.Label).ToHashSet();
        Ensure(every.SetEquals(labels), $"the unfiltered queue received {Py.Repr(SortedSet(every))}");
        Ensure(filtered.SetEquals(want),
            $"the two-object $or delivered {Py.Repr(SortedSet(filtered))}; expected exactly {Py.Repr(SortedSet(want))}");
    }

    private static async Task<List<string>> SubscribedEndpoints(IAmazonSimpleNotificationService sns, string topicArn)
    {
        var endpoints = new List<string>();
        await foreach (var page in sns.Paginators.ListSubscriptionsByTopic(new ListSubscriptionsByTopicRequest { TopicArn = topicArn }).Responses)
        {
            endpoints.AddRange((page.Subscriptions ?? []).Select(s => s.Endpoint));
        }

        return endpoints;
    }

    private static Task Publish(IAmazonSimpleNotificationService sns, string topicArn, string label, string? tier, string? zone)
    {
        var attrs = new Dictionary<string, SnsMessageAttributeValue> { ["label"] = new() { DataType = "String", StringValue = label } };
        foreach (var (name, value) in new[] { ("tier", tier), ("zone", zone) })
        {
            if (value is not null)
            {
                attrs[name] = new SnsMessageAttributeValue { DataType = "String", StringValue = value };
            }
        }

        return sns.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = label, MessageAttributes = attrs });
    }
}
