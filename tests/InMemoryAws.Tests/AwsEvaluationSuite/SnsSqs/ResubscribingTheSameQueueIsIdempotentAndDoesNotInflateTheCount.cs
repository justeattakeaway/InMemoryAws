// Translated from behavioral/sns__sqs/check_resubscribing_the_same_queue_is_idempotent_and_does_not_inflate_the_count.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.resubscribing-the-same-queue-is-idempotent-and-does-not-inflate-the-count</summary>
[Category("AwsEvaluationSuite")]
public sealed class ResubscribingTheSameQueueIsIdempotentAndDoesNotInflateTheCount
{
    private const string Check = "resubscribing-the-same-queue-is-idempotent-and-does-not-inflate-the-count";

    /// <summary>
    /// Resubscribing the same (topic, protocol, endpoint) triple is idempotent: it returns the
    /// existing SubscriptionArn and leaves the subscriber count unchanged, and a publish issued
    /// after the repeat call still reaches each queue exactly once, never twice.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.resubscribing-the-same-queue-is-idempotent-and-does-not-inflate-the-count")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var topic = await MakeTopic(ctx, tag: Check);
        var queues = new List<(string Url, string Arn)>();
        for (var i = 0; i < 2; i++)
        {
            queues.Add(await MakeQueue(ctx, allowTopic: topic, tag: Check));
        }

        var first = new List<string>();
        foreach (var q in queues)
        {
            first.Add(await MakeSubscription(ctx, topic, "sqs", q.Arn));
        }

        var again = new List<string>();
        foreach (var q in queues)
        {
            again.Add((await ctx.Sns.SubscribeAsync(new SubscribeRequest { TopicArn = topic, Protocol = "sqs", Endpoint = q.Arn })).SubscriptionArn);
        }

        Ensure(again.SequenceEqual(first), $"re-subscribing returned {Py.Repr(again)}, expected the original SubscriptionArns {Py.Repr(first)}");
        var listed = await Poll(() => ByTopic(ctx, topic), s => s.Count >= 2,
            description: "the topic lists its 2 subscriptions", repr: s => Py.Repr(s.Select(Row).ToList()));
        Ensure(listed.Select(s => s.SubscriptionArn).Order(StringComparer.Ordinal).SequenceEqual(first.Order(StringComparer.Ordinal)),
            $"after re-subscribing, the topic lists {Py.Repr(listed.Select(s => s.SubscriptionArn).ToList())}, " +
            $"expected exactly {Py.Repr(first.Order(StringComparer.Ordinal).ToList())}");
        var count = SqsCount(await SubscriptionsOf(ctx, [topic]));
        Ensure(count == 2, $"the SQS subscriber count after re-subscribing is {count}, expected 2");

        var mid = (await ctx.Sns.PublishAsync(new PublishRequest { TopicArn = topic, Message = FidelityContext.UniqueName("sim2real-scn-msg-") })).MessageId;
        var delivered = await CountDeliveries(ctx, queues.Select(q => q.Url).ToList());
        foreach (var q in queues)
        {
            var ids = delivered[q.Url];
            Ensure(ids.SequenceEqual([mid]),
                $"queue {q.Url} received {Py.Repr(ids)} for the one publish issued after the idempotent " +
                $"resubscribe, expected exactly one delivery carrying {Py.Repr(mid)}");
        }
    }

    /// <summary>
    /// Drain every message arriving at each url, returning {url: [MessageId, ...]}; once every url
    /// has received one, hold for max(3 × that latency, <paramref name="minHoldS"/>) for a late duplicate.
    /// </summary>
    private static async Task<Dictionary<string, List<string>>> CountDeliveries(FidelityContext ctx, List<string> urls, double minHoldS = 10.0)
    {
        var sqs = ctx.Sqs;
        var got = urls.ToDictionary(u => u, _ => new List<string>());
        var t0 = FidelityTime.StartNew();
        var deadline = 90.0;
        double? settledAt = null;
        while (t0.Elapsed.TotalSeconds < deadline)
        {
            foreach (var u in urls)
            {
                var resp = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
                {
                    QueueUrl = u, MaxNumberOfMessages = 10, WaitTimeSeconds = 2, MessageAttributeNames = ["All"],
                });
                foreach (var m in resp.Messages ?? [])
                {
                    got[u].Add((string)JsonNode.Parse(m.Body)!["MessageId"]!);
                    await sqs.DeleteMessageAsync(u, m.ReceiptHandle);
                }
            }

            if (settledAt is null && urls.All(u => got[u].Count > 0))
            {
                var latency = t0.Elapsed.TotalSeconds;
                settledAt = latency;
                deadline = Math.Min(deadline, settledAt.Value + Math.Max(3 * latency, minHoldS));
            }
        }

        return got;
    }
}
