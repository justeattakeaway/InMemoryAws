// Translated from behavioral/sns__sqs/check_refused_queue_delivery_dead_letters_the_notification_its_sibling_received.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Web;
using Amazon.SimpleNotificationService;
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using SnsMessageAttributeValue = Amazon.SimpleNotificationService.Model.MessageAttributeValue;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.refused-queue-delivery-dead-letters-the-notification-its-sibling-received</summary>
[Category("AwsEvaluationSuite")]
public sealed class RefusedQueueDeliveryDeadLettersTheNotificationItsSiblingReceived
{
    private const string Label = "sns-refused-queue-dlq-copy";

    private static readonly string[] SharedFields = ["Type", "MessageId", "TopicArn", "Subject", "Message", "Timestamp", "MessageAttributes"];

    private static readonly Regex Uuid = new("^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$");

    /// <summary>
    /// A queue whose policy refuses SNS gets nothing; its subscription's RedrivePolicy queue gets the
    /// same notification a permitted sibling subscription received, naming the refused subscription.
    /// Once the queue grants SNS, delivery reaches it and nothing more is dead-lettered.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.refused-queue-delivery-dead-letters-the-notification-its-sibling-received")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    [KnownFidelityGap(FidelityGap.SnsUngrantedQueues, "Kept deliberately: a queue with no policy still receives SNS deliveries, so nothing is refused or dead-lettered")]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var sqs = ctx.Sqs;

        var topicName = FidelityContext.UniqueName("sim2real-xsvc-refdlq-");
        var topic = (await sns.CreateTopicAsync(new CreateTopicRequest { Name = topicName, Tags = [new() { Key = "sim2real", Value = Label }] })).TopicArn;
        ctx.OnCleanup(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = topic }));
        var expectedTopic = $"arn:aws:sns:{ctx.Region}:{ctx.Account}:{topicName}";
        Ensure(topic == expectedTopic,
            "CreateTopic must return arn:aws:sns:<region>:<account>:<name> for this region, account " +
            $"and name; got a TopicArn of {topic.Split(':').Length} colon-separated parts");

        var (dlqUrl, dlqArn) = await CreateQueue(ctx, "sim2real-xsvc-refdlq-dlq-", Label, topic);
        var (peerUrl, peerArn) = await CreateQueue(ctx, "sim2real-xsvc-refdlq-peer-", Label, topic);
        // No policy at all: only the owning account may send, so SNS's delivery is refused.
        var (shutUrl, shutArn) = await CreateQueue(ctx, "sim2real-xsvc-refdlq-shut-", Label);

        var peerSub = await SubscribeChecked(ctx, topic, peerArn);
        var shutSub = await SubscribeChecked(ctx, topic, shutArn);
        var redrive = new JsonObject { ["deadLetterTargetArn"] = dlqArn };
        foreach (var sub in new[] { peerSub, shutSub })
        {
            await sns.SetSubscriptionAttributesAsync(new SetSubscriptionAttributesRequest
            {
                SubscriptionArn = sub, AttributeName = "RedrivePolicy", AttributeValue = redrive.ToJsonString(),
            });
            var stored = (await sns.GetSubscriptionAttributesAsync(new GetSubscriptionAttributesRequest { SubscriptionArn = sub })).Attributes;
            Ensure(JsonNode.DeepEquals(JsonNode.Parse(stored.GetValueOrDefault("RedrivePolicy", "{}")), redrive),
                $"GetSubscriptionAttributes must return the RedrivePolicy just set, got {Py.Repr(stored.GetValueOrDefault("RedrivePolicy"))}");
        }

        // Fresh queue policies take a moment to apply on the delivery path, so publish afresh
        // (bounded) until one publish is seen both at the permitted queue and in the DLQ.
        JsonObject? peerCopy = null, deadCopy = null;
        var publishedId = "";
        var latency = 0.0;
        var deadLatency = 0.0;
        var marker = "";
        for (var attempt = 0; attempt < 6; attempt++)
        {
            marker = FidelityContext.UniqueName("sim2real-xsvc-refdlq-msg-");
            var started = FidelityTime.StartNew();
            publishedId = (await sns.PublishAsync(new PublishRequest
            {
                TopicArn = topic, Message = marker, Subject = "refused-delivery",
                MessageAttributes = new() { ["origin"] = new SnsMessageAttributeValue { DataType = "String", StringValue = "refused-path" } },
            })).MessageId;
            Ensure(Uuid.IsMatch(publishedId), $"Publish must return a UUID MessageId, got one of length {publishedId.Length}");
            peerCopy = await AwaitMarker(ctx, peerUrl, marker, 40.0);
            if (peerCopy is null)
            {
                continue;
            }

            latency = started.Elapsed.TotalSeconds;
            deadCopy = await AwaitMarker(ctx, dlqUrl, marker, Math.Max(30.0, 3 * latency));
            if (deadCopy is not null)
            {
                deadLatency = started.Elapsed.TotalSeconds;
                break;
            }
        }

        Ensure(peerCopy is not null && deadCopy is not null,
            "no publish reached both the permitted queue and the dead-letter queue across 6 " +
            $"attempts; permitted copy seen={Py.Repr(peerCopy is not null)}, DLQ copy seen={Py.Repr(deadCopy is not null)}");
        var (peer, dead) = (peerCopy!, deadCopy!);

        Ensure(Get(dead, "MessageId") == publishedId,
            "the dead-lettered notification must carry the Publish MessageId; its MessageId " +
            $"is {(Get(dead, "MessageId") is not null ? "a different id" : "absent")}");
        var diff = SharedFields.Where(k => !JsonNode.DeepEquals(peer[k], dead[k]))
            .ToDictionary(k => k, k => (ReprJson(peer[k]), ReprJson(dead[k])));
        Ensure(diff.Count == 0,
            "the dead-lettered notification must equal the one the permitted subscription received " +
            $"on {Py.Repr(SharedFields.ToList())}; differing fields (permitted, dead-lettered): " +
            "{" + string.Join(", ", diff.Select(kv => $"{Py.Repr(kv.Key)}: ({kv.Value.Item1}, {kv.Value.Item2})")) + "}");
        Ensure(JsonNode.DeepEquals(dead["MessageAttributes"], new JsonObject { ["origin"] = new JsonObject { ["Type"] = "String", ["Value"] = "refused-path" } }),
            $"the dead-lettered notification must carry the published attribute, got {ReprJson(dead["MessageAttributes"])}");
        var named = (UnsubscribeTarget(dead), UnsubscribeTarget(peer));
        Ensure(named == (shutSub, peerSub),
            "each copy's UnsubscribeURL must name its own subscription (dead-lettered: the refused " +
            $"one, permitted: the sibling); matches were {Py.Repr((named.Item1 == shutSub, named.Item2 == peerSub))}");

        // Absence of a late or duplicate copy is held for three times the slower of the two
        // deliveries this publish made (the permitted copy and the retried dead-lettered one).
        var window = Math.Max(10.0, 3 * Math.Max(latency, deadLatency));
        var leaked = await Collect(ctx, shutUrl, window);
        Ensure(leaked.Count == 0, $"the refusing queue must receive nothing, got {Py.Repr(leaked)}");
        var count = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = shutUrl, AttributeNames = ["ApproximateNumberOfMessages"] }))
            .Attributes["ApproximateNumberOfMessages"];
        Ensure(count == "0", $"the refusing queue must hold no message, holds {Py.Repr(count)}");
        var extra = (await Collect(ctx, dlqUrl, window)).Where(b => b.Contains(marker, StringComparison.Ordinal)).ToList();
        Ensure(extra.Count == 0, $"only the refused subscription dead-letters, once; further DLQ copies {Py.Repr(extra)}");

        // Restore: grant SNS on the refusing queue; delivery reaches it and the DLQ stays clear.
        await AllowTopic(ctx, shutUrl, shutArn, topic);
        JsonObject? restored = null;
        var late = new List<string>();
        var again = "";
        for (var attempt = 0; attempt < 6; attempt++)
        {
            again = FidelityContext.UniqueName("sim2real-xsvc-refdlq-ok-");
            await sns.PublishAsync(new PublishRequest { TopicArn = topic, Message = again, Subject = "refused-delivery" });
            restored = await AwaitMarker(ctx, shutUrl, again, 40.0);
            if (restored is not null)
            {
                late = (await Collect(ctx, dlqUrl, window)).Where(b => b.Contains(again, StringComparison.Ordinal)).ToList();
                break;
            }
        }

        Ensure(restored is not null, "after its policy granted SNS the queue never received a publish across 6 attempts");
        Ensure(Get(restored!, "Message") == again && UnsubscribeTarget(restored!) == shutSub,
            $"the restored delivery must be the published message on its own subscription, got Message={Py.Repr(Get(restored!, "Message"))}");
        Ensure(late.Count == 0, $"a delivered publish must not also be dead-lettered, got {Py.Repr(late)}");
    }

    /// <summary>An SQS subscription, removed before either end; checks its ARN is the topic's plus a uuid.</summary>
    private static async Task<string> SubscribeChecked(FidelityContext ctx, string topic, string queueArn)
    {
        var sub = await Subscribe(ctx, topic, queueArn);
        var cut = sub.LastIndexOf(':');
        var (prefix, suffix) = (sub[..cut], sub[(cut + 1)..]);
        Ensure(prefix == topic && Uuid.IsMatch(suffix),
            $"Subscribe must return <TopicArn>:<uuid>; prefix is the topic ARN={Py.Repr(prefix == topic)}, " +
            $"suffix is a UUID={Py.Repr(Uuid.IsMatch(suffix))}");
        return sub;
    }

    /// <summary>The SubscriptionArn an envelope's UnsubscribeURL names.</summary>
    private static string? UnsubscribeTarget(JsonObject envelope)
    {
        var url = Get(envelope, "UnsubscribeURL") ?? "";
        var query = Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.Query : "";
        return HttpUtility.ParseQueryString(query)["SubscriptionArn"];
    }

    private static double BudgetS(FidelityContext ctx, double capS) => Math.Max(1.0, Math.Min(capS, ctx.TimeLeftSeconds - 10.0));

    /// <summary>Long-poll a queue for the envelope whose Message is <paramref name="marker"/>; null once <paramref name="waitS"/> passes.</summary>
    private static async Task<JsonObject?> AwaitMarker(FidelityContext ctx, string url, string marker, double waitS)
    {
        var deadline = FidelityTime.StartNew();
        var budget = BudgetS(ctx, waitS);
        while (deadline.Elapsed < TimeSpan.FromSeconds(budget))
        {
            foreach (var msg in await ReceiveAndDelete(ctx, url, waitSeconds: 2))
            {
                var envelope = JsonNode.Parse(msg.Body)!.AsObject();
                if (Get(envelope, "Message") == marker)
                {
                    return envelope;
                }
            }
        }

        return null;
    }

    /// <summary>Every body a queue yields over the full window, for an absence assertion; the window is never shortened.</summary>
    private static async Task<List<string>> Collect(FidelityContext ctx, string url, double windowS)
    {
        var left = ctx.TimeLeftSeconds;
        Ensure(left - 10.0 >= windowS, $"an absence window of {windowS:F0} s needs that much time left; {left:F0} s remain");
        var deadline = FidelityTime.StartNew();
        var bodies = new List<string>();
        while (windowS - deadline.Elapsed.TotalSeconds is var remaining && remaining > 0)
        {
            var pollS = Math.Max(1, Math.Min(20, (int)remaining));
            bodies.AddRange((await ReceiveAndDelete(ctx, url, waitSeconds: pollS)).Select(m => m.Body));
        }

        return bodies;
    }
}
