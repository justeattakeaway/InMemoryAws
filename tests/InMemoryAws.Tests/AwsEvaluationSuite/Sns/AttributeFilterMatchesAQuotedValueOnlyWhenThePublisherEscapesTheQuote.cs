// Translated from behavioral/sns/check_attribute_filter_matches_a_quoted_value_only_when_the_publisher_escapes_the_quote.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsCheckSteps;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.attribute-filter-matches-a-quoted-value-only-when-the-publisher-escapes-the-quote</summary>
[Category("AwsEvaluationSuite")]
public sealed class AttributeFilterMatchesAQuotedValueOnlyWhenThePublisherEscapesTheQuote
{
    private const string Check = "attribute-filter-matches-a-quoted-value-only-when-the-publisher-escapes-the-quote";

    // The attribute value the filter names, holding two double quotes.
    private const string Plain = "say \"hi\"";

    // The same value with each quote escaped by a backslash, as the publisher must send it.
    private const string Escaped = "say \\\"hi\\\"";

    // A plain value both filters list too, used to prove each filtered subscription is live.
    private const string MarkerValue = "live-marker";

    /// <summary>
    /// An attribute filter listing a value with double quotes matches only a published value whose
    /// quotes are backslash-escaped; the raw value is withheld, and so is a policy escaping it twice.
    /// Reference: https://docs.aws.amazon.com/sns/latest/dg/subscription-filter-policy-constraints.html
    /// </summary>
    [Test]
    [DisplayName("sns.attribute-filter-matches-a-quoted-value-only-when-the-publisher-escapes-the-quote")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var topicArn = await CreateTopicNamed(ctx, FidelityContext.UniqueName("sim2real-quote-topic-"), Check);
        Ensure(IsTopicArnWithPrefix(ctx, "sim2real-quote-topic-", topicArn),
            $"CreateTopic returned an ARN of an unexpected shape: {Py.Repr(ArnHead(topicArn))}");

        var (controlUrl, controlArn) = await CreateQueue(ctx, "sim2real-quote-all-", Check, topicArn);
        var (singleUrl, singleArn) = await CreateQueue(ctx, "sim2real-quote-single-", Check, topicArn);
        var (doubleUrl, doubleArn) = await CreateQueue(ctx, "sim2real-quote-double-", Check, topicArn);

        // The policy text JSON-encodes the value once; the second policy escapes its quotes again first.
        var singlePolicy = PyDumps(new JsonObject { ["label"] = new JsonArray(Plain, MarkerValue) });
        var doublePolicy = PyDumps(new JsonObject { ["label"] = new JsonArray(Escaped, MarkerValue) });
        await SubscribeUuid(ctx, topicArn, controlArn, new() { ["RawMessageDelivery"] = "true" });
        var singleSub = await SubscribeUuid(ctx, topicArn, singleArn, new() { ["RawMessageDelivery"] = "true", ["FilterPolicy"] = singlePolicy });
        var doubleSub = await SubscribeUuid(ctx, topicArn, doubleArn, new() { ["RawMessageDelivery"] = "true", ["FilterPolicy"] = doublePolicy });
        foreach (var (sub, text) in new[] { (singleSub, singlePolicy), (doubleSub, doublePolicy) })
        {
            var stored = await SubscriptionAttribute(ctx, sub, "FilterPolicy");
            Ensure(SameJson(stored, text), $"the subscription stored FilterPolicy {Py.Repr(stored)}, expected the policy {Py.Repr(text)}");
        }

        await MakeLive(ctx, topicArn, new() { ["single"] = singleUrl, ["double"] = doubleUrl });

        var rawBody = FidelityContext.UniqueName("raw-quote-");
        var escapedBody = FidelityContext.UniqueName("escaped-quote-");
        await Publish(ctx, topicArn, rawBody, Plain);
        await Publish(ctx, topicArn, escapedBody, Escaped);

        // Both publishes reach the unfiltered subscription: the topic accepted each one.
        var budget = Within(ctx, 10.0, 120.0, 60.0);
        var start = FidelityTime.StartNew();
        var controlSeen = new HashSet<string>();
        var singleSeen = new HashSet<string>();
        var doubleSeen = new HashSet<string>();
        while (!(controlSeen.Contains(rawBody) && controlSeen.Contains(escapedBody) && singleSeen.Contains(escapedBody)))
        {
            if (Past(start, budget))
            {
                throw Fail($"after {Seconds(budget)}s the unfiltered queue had {Py.Repr(SortedSet(controlSeen))} and the " +
                    $"once-encoded filter had {Py.Repr(SortedSet(singleSeen))}; both expected the escaped publish");
            }

            controlSeen.UnionWith(await TakeBodies(ctx, controlUrl));
            singleSeen.UnionWith(await TakeBodies(ctx, singleUrl));
            doubleSeen.UnionWith(await TakeBodies(ctx, doubleUrl));
        }

        var window = Math.Max(10.0, 3.0 * start.Elapsed.TotalSeconds);
        var hold = FidelityTime.StartNew();
        while (hold.Elapsed.TotalSeconds < window)
        {
            singleSeen.UnionWith(await TakeBodies(ctx, singleUrl));
            doubleSeen.UnionWith(await TakeBodies(ctx, doubleUrl));
        }

        Ensure(!singleSeen.Contains(rawBody),
            $"the filter listing {Py.Repr(Plain)} delivered the publish whose value carried unescaped quotes; " +
            $"it received {Py.Repr(SortedSet(singleSeen))}");

        // A late duplicate of a live marker is legal; only the two quoted publishes are graded here.
        var quotedInDouble = SortedSet(doubleSeen.Where(b => b == rawBody || b == escapedBody));
        Ensure(quotedInDouble.Count == 0,
            $"the filter escaping the quotes twice delivered {Py.Repr(quotedInDouble)} within " +
            $"{Seconds(window)}s; it matches neither publish");
    }

    private static async Task Publish(FidelityContext ctx, string topicArn, string body, string value) =>
        await ctx.Sns.PublishAsync(new PublishRequest
        {
            TopicArn = topicArn, Message = body, MessageAttributes = new() { ["label"] = StringAttribute(value) },
        });

    /// <summary>Publish a plainly matching marker until every filtered subscription has delivered one.</summary>
    private static async Task MakeLive(FidelityContext ctx, string topicArn, Dictionary<string, string> pending)
    {
        for (var round = 0; round < 8; round++)
        {
            await Publish(ctx, topicArn, FidelityContext.UniqueName("marker-"), MarkerValue);
            var deadline = FidelityTime.StartNew();
            while (pending.Count > 0 && deadline.Elapsed < TimeSpan.FromSeconds(20))
            {
                foreach (var name in SortedSet(pending.Keys))
                {
                    if ((await TakeBodies(ctx, pending[name])).Any(b => b.StartsWith("marker-", StringComparison.Ordinal)))
                    {
                        pending.Remove(name);
                    }
                }
            }

            if (pending.Count == 0)
            {
                return;
            }
        }

        throw Fail($"filtered subscriptions {Py.Repr(SortedSet(pending.Keys))} never delivered a matching marker");
    }
}
