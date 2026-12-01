// Translated from behavioral/sns__sqs/check_standard_queue_receives_from_a_standard_and_a_fifo_topic.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.standard-queue-receives-from-a-standard-and-a-fifo-topic</summary>
[Category("AwsEvaluationSuite")]
public sealed class StandardQueueReceivesFromAStandardAndAFifoTopic
{
    private const string Check = "standard-queue-receives-from-a-standard-and-a-fifo-topic";
    private const int ReceiveWaitS = 90;
    private const int Ordered = 3;

    /// <summary>
    /// A standard queue receives from both a standard and a FIFO topic, and a FIFO queue on the
    /// FIFO topic gets its group's notifications in publish order with their sequence numbers.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.standard-queue-receives-from-a-standard-and-a-fifo-topic")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;

        var (stdUrl, stdArn) = await CreateQueue(ctx, "sim2real-xsvc-tt-", Check);
        var (fifoUrl, fifoArn) = await CreateQueue(ctx, "sim2real-xsvc-tt-", Check, fifo: true);
        var stdTopic = await CreateTopic(ctx, "sim2real-xsvc-tt-", Check);
        var fifoTopic = await CreateTopic(ctx, "sim2real-xsvc-tt-", Check, fifo: true);
        await AllowTopics(ctx, stdUrl, stdArn, [stdTopic, fifoTopic]);
        await AllowTopics(ctx, fifoUrl, fifoArn, [fifoTopic]);

        foreach (var (topic, endpoint) in new[] { (stdTopic, stdArn), (fifoTopic, stdArn), (fifoTopic, fifoArn) })
        {
            await Subscribe(ctx, topic, endpoint);
        }

        var stdMsg = (await sns.PublishAsync(new PublishRequest { TopicArn = stdTopic, Message = "standard-topic-note" })).MessageId;
        var ordered = new List<(string, string, string?)>();
        for (var i = 0; i < Ordered; i++)
        {
            var resp = await sns.PublishAsync(new PublishRequest
            {
                TopicArn = fifoTopic, Message = $"step-{i}", MessageGroupId = "order-7",
                MessageDeduplicationId = $"step-{i}-{FidelityContext.UniqueName("d")}",
            });
            ordered.Add((resp.MessageId, $"step-{i}", resp.SequenceNumber));
        }

        var onStd = (await ReceiveDistinct(ctx, stdUrl, 1 + Ordered)).ToDictionary(p => Get(p.Envelope, "MessageId")!, p => (Get(p.Envelope, "TopicArn"), Get(p.Envelope, "Message")));
        var wantStd = new Dictionary<string, (string?, string?)> { [stdMsg] = (stdTopic, "standard-topic-note") };
        foreach (var (mid, body, _) in ordered)
        {
            wantStd[mid] = (fifoTopic, body);
        }

        Ensure(onStd.Count == wantStd.Count && onStd.All(kv => wantStd.TryGetValue(kv.Key, out var v) && v == kv.Value),
            $"the standard queue received {Py.Repr(onStd.Values.Select(v => v.Item2).Order(StringComparer.Ordinal).ToList())}, topic match " +
            $"{Py.Repr(wantStd.Select(kv => onStd.TryGetValue(kv.Key, out var g) && g == kv.Value).ToList())}; expected one note from the " +
            $"standard topic and {Ordered} from the FIFO topic");

        var onFifo = await ReceiveDistinct(ctx, fifoUrl, Ordered);
        var seq = onFifo.Select(p => (Get(p.Envelope, "MessageId")!, Get(p.Envelope, "Message")!, Get(p.Envelope, "SequenceNumber"))).ToList();
        Ensure(seq.SequenceEqual(ordered),
            $"the FIFO queue received {Py.Repr(seq.Select(s => (s.Item2, s.Item3)).ToList())}, expected " +
            $"{Py.Repr(ordered.Select(s => (s.Item2, s.Item3)).ToList())} in publish order");
        var groups = onFifo.Select(p => p.Attributes.GetValueOrDefault("MessageGroupId")).ToList();
        Ensure(groups.All(g => g == "order-7") && groups.Count == Ordered, $"FIFO queue message groups were {Py.Repr(groups)}");
    }

    private static async Task AllowTopics(FidelityContext ctx, string url, string queueArn, List<string> topicArns)
    {
        var statements = topicArns.Select((arn, i) => (JsonNode?)new JsonObject
        {
            ["Sid"] = $"Topic{i}",
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["Service"] = "sns.amazonaws.com" },
            ["Action"] = "sqs:SendMessage",
            ["Resource"] = queueArn,
            ["Condition"] = new JsonObject { ["ArnEquals"] = new JsonObject { ["aws:SourceArn"] = arn } },
        }).ToArray();
        var policy = new JsonObject { ["Version"] = "2012-10-17", ["Statement"] = new JsonArray(statements) };
        await ctx.Sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest { QueueUrl = url, Attributes = new() { ["Policy"] = policy.ToJsonString() } });
    }

    /// <summary>(envelope, system attributes) pairs in receive order until <paramref name="want"/> distinct ones arrived.</summary>
    private static async Task<List<(JsonObject Envelope, Dictionary<string, string> Attributes)>> ReceiveDistinct(FidelityContext ctx, string url, int want)
    {
        var sqs = ctx.Sqs;
        var got = new List<(JsonObject, Dictionary<string, string>)>();
        var ids = new HashSet<string>();
        var deadline = FidelityTime.StartNew();
        while (ids.Count < want)
        {
            Ensure(deadline.Elapsed < TimeSpan.FromSeconds(ReceiveWaitS), $"only {ids.Count} of {want} notifications arrived in {ReceiveWaitS}s");
            var resp = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 5, MessageSystemAttributeNames = ["MessageGroupId"],
            });
            foreach (var m in resp.Messages ?? [])
            {
                var env = JsonNode.Parse(m.Body)!.AsObject();
                if (ids.Add(Get(env, "MessageId")!))
                {
                    got.Add((env, m.Attributes ?? []));
                }

                await sqs.DeleteMessageAsync(url, m.ReceiptHandle);
            }
        }

        return got;
    }
}
