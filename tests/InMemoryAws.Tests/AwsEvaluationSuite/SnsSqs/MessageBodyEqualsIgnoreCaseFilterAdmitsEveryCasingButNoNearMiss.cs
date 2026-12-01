// Translated from behavioral/sns__sqs/check_message_body_equals_ignore_case_filter_admits_every_casing_but_no_near_miss.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.message-body-equals-ignore-case-filter-admits-every-casing-but-no-near-miss</summary>
[Category("AwsEvaluationSuite")]
public sealed class MessageBodyEqualsIgnoreCaseFilterAdmitsEveryCasingButNoNearMiss
{
    private const string Tag = "sns-body-eq-icase";

    // label -> the body's plan.tier value.
    private static readonly (string Label, string Tier)[] Tiers =
    [
        ("exact", "Silver"),
        ("upper", "SILVER"),
        ("lower", "silver"),
        ("mixed", "sIlVeR"),
        ("longer", "Silverware"),
        ("spaced", "Silver "),
        ("other", "Bronze"),
    ];

    private static readonly HashSet<string> AnyCase = ["exact", "upper", "lower", "mixed"];

    /// <summary>
    /// A MessageBody <c>equals-ignore-case</c> filter delivers a value in any casing but not a longer
    /// value, a trailing space or another word, while the plain exact-match policy on the same key
    /// delivers only the identical casing.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.message-body-equals-ignore-case-filter-admits-every-casing-but-no-near-miss")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;

        var topicArn = await CreateTopic(ctx, "sim2real-xsvc-eqic-", Tag);
        var (allUrl, allArn) = await CreateQueue(ctx, "sim2real-xsvc-eqicall-", Tag, topicArn);
        var (icaseUrl, icaseArn) = await CreateQueue(ctx, "sim2real-xsvc-eqicflt-", Tag, topicArn);
        var (exactUrl, exactArn) = await CreateQueue(ctx, "sim2real-xsvc-eqicexa-", Tag, topicArn);

        await SubscribeBody(ctx, topicArn, allArn, null);
        var icasePolicy = new JsonObject { ["plan"] = new JsonObject { ["tier"] = new JsonArray(new JsonObject { ["equals-ignore-case"] = "Silver" }) } };
        var icaseSub = await SubscribeBody(ctx, topicArn, icaseArn, icasePolicy);
        await SubscribeBody(ctx, topicArn, exactArn, new JsonObject { ["plan"] = new JsonObject { ["tier"] = new JsonArray("Silver") } });

        var stored = (await sns.GetSubscriptionAttributesAsync(new GetSubscriptionAttributesRequest { SubscriptionArn = icaseSub })).Attributes["FilterPolicy"];
        Ensure(JsonNode.DeepEquals(JsonNode.Parse(stored), icasePolicy), $"the stored FilterPolicy reads {stored}");

        var started = FidelityTime.StartNew();
        foreach (var (label, tier) in Tiers)
        {
            await sns.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = Body(label, tier) });
        }

        // The unfiltered queue is the barrier for both filtered ones.
        var labels = Tiers.Select(t => t.Label).ToHashSet();
        var reachedAll = new HashSet<string>();
        while (!reachedAll.SetEquals(labels))
        {
            Ensure(started.Elapsed < TimeSpan.FromSeconds(120),
                $"the unfiltered queue received only {Py.Repr(Sorted(reachedAll))} of {Py.Repr(Sorted(labels))}");
            reachedAll.UnionWith(await LabelsFrom(ctx, allUrl));
        }

        var latency = started.Elapsed.TotalSeconds;

        var icaseSeen = new List<string>();
        var exactSeen = new List<string>();
        var hold = FidelityTime.StartNew();
        var holdFor = TimeSpan.FromSeconds(Math.Max(10.0, 3 * latency));
        while (hold.Elapsed < holdFor || !AnyCase.IsSubsetOf(icaseSeen) || !exactSeen.Contains("exact"))
        {
            Ensure(hold.Elapsed < holdFor + TimeSpan.FromSeconds(120),
                $"the filtered queues saw ignore-case {Py.Repr(Sorted(icaseSeen))} and exact " +
                $"{Py.Repr(Sorted(exactSeen))} without completing");
            icaseSeen.AddRange(await LabelsFrom(ctx, icaseUrl));
            exactSeen.AddRange(await LabelsFrom(ctx, exactUrl));
        }

        // A publish both policies match, sent after every near miss has been fanned out, must reach
        // both queues before absence is graded; each drained queue must then hold nothing.
        await sns.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = Body("closer", "Silver") });
        var closerBy = FidelityTime.StartNew();
        while (!icaseSeen.Contains("closer") || !exactSeen.Contains("closer"))
        {
            Ensure(closerBy.Elapsed < TimeSpan.FromSeconds(120),
                "the trailing 'Silver' publish reached ignore-case " +
                $"{(icaseSeen.Contains("closer") ? "True" : "False")} and exact {(exactSeen.Contains("closer") ? "True" : "False")}, not both");
            icaseSeen.AddRange(await LabelsFrom(ctx, icaseUrl));
            exactSeen.AddRange(await LabelsFrom(ctx, exactUrl));
        }

        var depthBy = FidelityTime.StartNew();
        while ((await Depth(ctx, icaseUrl), await Depth(ctx, exactUrl)) is var depths && depths != ((0, 0), (0, 0)))
        {
            Ensure(depthBy.Elapsed < TimeSpan.FromSeconds(60),
                $"the drained ignore-case and exact queues still report {Py.Repr(depths)} " +
                "(visible, in-flight) messages");
            icaseSeen.AddRange(await LabelsFrom(ctx, icaseUrl));
            exactSeen.AddRange(await LabelsFrom(ctx, exactUrl));
        }

        var icaseGot = icaseSeen.ToHashSet();
        icaseGot.Remove("closer");
        var exactGot = exactSeen.ToHashSet();
        exactGot.Remove("closer");
        Ensure(icaseGot.SetEquals(AnyCase), $"equals-ignore-case delivered {Py.Repr(Sorted(icaseGot))}; expected {Py.Repr(Sorted(AnyCase))}");
        Ensure(exactGot.SetEquals(["exact"]), $"the exact-match policy delivered {Py.Repr(Sorted(exactGot))}; expected only ['exact']");
    }

    private static string Body(string label, string tier) =>
        new JsonObject { ["label"] = label, ["plan"] = new JsonObject { ["tier"] = tier } }.ToJsonString();

    private static Task<string> SubscribeBody(FidelityContext ctx, string topicArn, string queueArn, JsonObject? policy)
    {
        var attrs = new Dictionary<string, string> { ["RawMessageDelivery"] = "true" };
        if (policy is not null)
        {
            attrs["FilterPolicyScope"] = "MessageBody";
            attrs["FilterPolicy"] = policy.ToJsonString();
        }

        return Subscribe(ctx, topicArn, queueArn, attrs);
    }

    private static List<string> Sorted(IEnumerable<string> items) => items.Distinct().Order(StringComparer.Ordinal).ToList();

    /// <summary>One receive round: the labels of what arrived, each message deleted once read.</summary>
    private static async Task<List<string>> LabelsFrom(FidelityContext ctx, string url) =>
        (await ReceiveAndDelete(ctx, url, waitSeconds: 1)).Select(m => (string)JsonNode.Parse(m.Body)!["label"]!).ToList();

    /// <summary>The queue's (visible, in-flight) message counts.</summary>
    private static async Task<(int, int)> Depth(FidelityContext ctx, string url)
    {
        var attrs = (await ctx.Sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest
        {
            QueueUrl = url, AttributeNames = ["ApproximateNumberOfMessages", "ApproximateNumberOfMessagesNotVisible"],
        })).Attributes;
        return (int.Parse(attrs["ApproximateNumberOfMessages"], System.Globalization.CultureInfo.InvariantCulture),
            int.Parse(attrs["ApproximateNumberOfMessagesNotVisible"], System.Globalization.CultureInfo.InvariantCulture));
    }
}
