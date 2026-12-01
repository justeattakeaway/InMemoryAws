// Translated from behavioral/sns__sqs/check_anything_but_prefix_attribute_policy_splits_publishes_with_its_prefix_complement.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using SnsMessageAttributeValue = Amazon.SimpleNotificationService.Model.MessageAttributeValue;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.anything-but-prefix-attribute-policy-splits-publishes-with-its-prefix-complement</summary>
[Category("AwsEvaluationSuite")]
public sealed class AnythingButPrefixAttributePolicySplitsPublishesWithItsPrefixComplement
{
    private const string Tag = "anything-but-prefix-split";

    // label -> the `event` attribute value it is published with (null: published without `event`).
    private static readonly (string Label, string? Event)[] Publishes =
    [
        ("cancelled", "order-cancelled"),
        ("underscore", "order_number"),
        ("other-word", "data-entry"),
        ("upper-case", "Order-shipped"),
        ("bare-prefix", "order-"),
        ("no-event", null),
    ];

    private static JsonObject Excluding() => new() { ["event"] = new JsonArray(new JsonObject { ["anything-but"] = new JsonObject { ["prefix"] = "order-" } }) };

    private static JsonObject Including() => new() { ["event"] = new JsonArray(new JsonObject { ["prefix"] = "order-" }) };

    /// <summary>
    /// An attribute policy <c>anything-but {prefix: "order-"}</c> withholds exactly the publishes whose
    /// <c>event</c> starts with <c>order-</c> (case-sensitive) and any publish lacking <c>event</c>; a twin <c>prefix</c>
    /// subscription receives exactly the <c>order-</c> publishes, and a publish lacking <c>event</c> reaches neither.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.anything-but-prefix-attribute-policy-splits-publishes-with-its-prefix-complement")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;

        var topicArn = await CreateTopic(ctx, "sim2real-xsvc-abprefix-", Tag);
        var (exclUrl, exclArn) = await CreateQueue(ctx, "sim2real-xsvc-abprefix-excl-", Tag, topicArn);
        var (inclUrl, inclArn) = await CreateQueue(ctx, "sim2real-xsvc-abprefix-incl-", Tag, topicArn);

        foreach (var (queueArn, policy) in new[] { (exclArn, Excluding()), (inclArn, Including()) })
        {
            await Subscribe(ctx, topicArn, queueArn, new() { ["RawMessageDelivery"] = "true", ["FilterPolicy"] = policy.ToJsonString() });
        }

        foreach (var (label, @event) in Publishes)
        {
            var attrs = new Dictionary<string, SnsMessageAttributeValue> { ["channel"] = new() { DataType = "String", StringValue = "web" } };
            if (@event is not null)
            {
                attrs["event"] = new SnsMessageAttributeValue { DataType = "String", StringValue = @event };
            }

            await sns.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = label, MessageAttributes = attrs });
        }

        HashSet<string> wantExcl = ["underscore", "other-word", "upper-case"];
        HashSet<string> wantIncl = ["cancelled", "bare-prefix"];
        var seen = await Gather(ctx, new() { [exclUrl] = wantExcl, [inclUrl] = wantIncl });
        await AssertDrained(ctx, exclUrl, "anything-but prefix");
        await AssertDrained(ctx, inclUrl, "prefix twin");

        var (gotExcl, gotIncl) = (seen[exclUrl].ToHashSet(), seen[inclUrl].ToHashSet());
        Ensure(gotExcl.SetEquals(wantExcl),
            $"anything-but prefix 'order-' subscription received {Py.Repr(Sorted(gotExcl))}, " +
            $"expected exactly {Py.Repr(Sorted(wantExcl))}");
        Ensure(gotIncl.SetEquals(wantIncl),
            $"prefix 'order-' twin subscription received {Py.Repr(Sorted(gotIncl))}, " +
            $"expected exactly {Py.Repr(Sorted(wantIncl))}");
        Ensure(!gotExcl.Contains("no-event") && !gotIncl.Contains("no-event"),
            $"a publish without the 'event' attribute reached a queue: excl={Py.Repr(Sorted(gotExcl))} " +
            $"incl={Py.Repr(Sorted(gotIncl))}");
    }

    private static List<string> Sorted(IEnumerable<string> items) => items.Order(StringComparer.Ordinal).ToList();

    /// <summary>Bodies received from <paramref name="url"/> in one short poll, deleted once read.</summary>
    private static async Task<List<string>> LabelsFrom(FidelityContext ctx, string url) =>
        (await ReceiveAndDelete(ctx, url, waitSeconds: 2, batchDelete: true)).Select(m => m.Body).ToList();

    /// <summary>Read every queue until each holds its wanted labels, then for max(10 s, 3L) more.</summary>
    private static async Task<Dictionary<string, List<string>>> Gather(FidelityContext ctx, Dictionary<string, HashSet<string>> want, double budgetS = 150.0)
    {
        var start = FidelityTime.StartNew();
        var seen = want.Keys.ToDictionary(url => url, _ => new List<string>());
        double? latency = null;
        while (true)
        {
            foreach (var url in want.Keys)
            {
                seen[url].AddRange(await LabelsFrom(ctx, url));
            }

            var elapsed = start.Elapsed.TotalSeconds;
            if (latency is null && want.All(w => w.Value.IsSubsetOf(seen[w.Key])))
            {
                latency = elapsed;
            }

            if (latency is { } l && elapsed >= l + Math.Max(10.0, 3 * l))
            {
                return seen;
            }

            if (latency is null && elapsed > budgetS)
            {
                var missing = want.ToDictionary(w => w.Key.Split('/')[^1], w => Sorted(w.Value.Except(seen[w.Key])));
                throw Fail($"expected deliveries never arrived within {budgetS}s: {Py.Repr(missing)}");
            }
        }
    }

    /// <summary>The queue's own counters show no message left over beyond those received and deleted.</summary>
    private static async Task AssertDrained(FidelityContext ctx, string url, string what, double budgetS = 60.0)
    {
        var deadline = FidelityTime.StartNew();
        var delay = 1.0;
        while (true)
        {
            var attrs = (await ctx.Sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest
            {
                QueueUrl = url, AttributeNames = ["ApproximateNumberOfMessages", "ApproximateNumberOfMessagesNotVisible"],
            })).Attributes;
            var counts = new Dictionary<string, int>
            {
                ["ApproximateNumberOfMessages"] = int.Parse(attrs["ApproximateNumberOfMessages"], System.Globalization.CultureInfo.InvariantCulture),
                ["ApproximateNumberOfMessagesNotVisible"] = int.Parse(attrs["ApproximateNumberOfMessagesNotVisible"], System.Globalization.CultureInfo.InvariantCulture),
            };
            if (counts.Values.All(v => v == 0))
            {
                return;
            }

            if (deadline.Elapsed > TimeSpan.FromSeconds(budgetS))
            {
                throw Fail($"{what} queue still counts messages after its reads: {Py.Repr(counts)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(delay));
            delay = Math.Min(delay * 2, 8.0);
        }
    }
}
