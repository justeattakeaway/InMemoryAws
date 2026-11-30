// Translated from behavioral/sns__sqs/check_topic_confirmed_counter_keeps_counting_a_deleted_queues_subscription.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.topic-confirmed-counter-keeps-counting-a-deleted-queues-subscription</summary>
[Category("AwsEvaluationSuite")]
public sealed class TopicConfirmedCounterKeepsCountingADeletedQueuesSubscription
{
    private const string Check = "topic-confirmed-counter-keeps-counting-a-deleted-queues-subscription";

    /// <summary>
    /// GetTopicAttributes' SubscriptionsConfirmed counts subscriptions, not live endpoints: deleting a
    /// subscribed queue leaves the count unchanged, while unsubscribing moves it within the same window.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.topic-confirmed-counter-keeps-counting-a-deleted-queues-subscription")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var sqs = ctx.Sqs;
        var topic = await CreateTopic(ctx, "sim2real-scn-subtopic-", Check);
        var queues = new List<(string Url, string Arn, string Name)>();
        for (var i = 0; i < 3; i++)
        {
            var (url, arn) = await CreateQueue(ctx, "sim2real-scn-subq-", Check);
            queues.Add((url, arn, url[(url.LastIndexOf('/') + 1)..]));
        }

        var subs = new List<string>();
        foreach (var q in queues)
        {
            subs.Add(await Subscribe(ctx, topic, q.Arn));
        }

        async Task<string> Confirmed() =>
            (await sns.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = topic })).Attributes["SubscriptionsConfirmed"];

        await PollUntil(Confirmed, c => c == "3", "SubscriptionsConfirmed counts three SQS subscribers");

        // Control: unsubscribing is what moves the counter, and how long it takes here is L.
        var started = FidelityTime.StartNew();
        await sns.UnsubscribeAsync(new UnsubscribeRequest { SubscriptionArn = subs[2] });
        await PollUntil(Confirmed, c => c == "2", "SubscriptionsConfirmed drops to 2 after Unsubscribe");
        var latency = started.Elapsed.TotalSeconds;

        await sqs.DeleteQueueAsync(queues[1].Url);
        await PollUntil(() => QueueLookupCode(sqs, queues[1].Name), c => c == "AWS.SimpleQueueService.NonExistentQueue", "the deleted queue stops resolving");

        // An absence window calibrated on the control: at least 3x the latency Unsubscribe needed.
        var window = Math.Max(15.0, 3.0 * latency);
        var reads = new List<string>();
        var deadline = FidelityTime.StartNew();
        while (deadline.Elapsed < TimeSpan.FromSeconds(window))
        {
            reads.Add(await Confirmed());
            if (reads[^1] != "2")
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(3.0));
        }

        Ensure(reads.Count > 0 && reads.All(r => r == "2"),
            $"over {window:F0}s after the queue was deleted SubscriptionsConfirmed read {Py.Repr(reads)}; the " +
            "subscription outlives its endpoint, so the counter must hold at 2 (Unsubscribe moved it " +
            $"in {latency:F0}s)");
        var attrs = (await sns.GetSubscriptionAttributesAsync(new GetSubscriptionAttributesRequest { SubscriptionArn = subs[1] })).Attributes;
        Ensure((attrs["Endpoint"], attrs["PendingConfirmation"]) == (queues[1].Arn, "false"),
            $"the orphaned subscription reads Endpoint={Py.Repr(attrs["Endpoint"])} PendingConfirmation={Py.Repr(attrs["PendingConfirmation"])}");

        // Unsubscribing the orphan is what finally removes it from the count.
        await sns.UnsubscribeAsync(new UnsubscribeRequest { SubscriptionArn = subs[1] });
        await PollUntil(Confirmed, c => c == "1", "SubscriptionsConfirmed drops to 1 once the orphan is unsubscribed");
    }

    private static async Task<string> QueueLookupCode(Amazon.SQS.AmazonSQSClient sqs, string name)
    {
        var error = await FidelityContext.CaptureError(() => sqs.GetQueueUrlAsync(new GetQueueUrlRequest { QueueName = name }));
        return error is null ? "OK" : error.Code ?? "";
    }

    /// <summary>Poll probe() until predicate(result); raises naming the last observation.</summary>
    private static async Task<string> PollUntil(Func<Task<string>> probe, Func<string, bool> predicate, string description, double timeoutS = 120.0, double intervalS = 2.0)
    {
        var deadline = FidelityTime.StartNew();
        while (true)
        {
            var last = await probe();
            if (predicate(last))
            {
                return last;
            }

            Ensure(deadline.Elapsed < TimeSpan.FromSeconds(timeoutS), $"{description} not met within {timeoutS}s; last {Py.Repr(last)}");
            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
        }
    }
}
