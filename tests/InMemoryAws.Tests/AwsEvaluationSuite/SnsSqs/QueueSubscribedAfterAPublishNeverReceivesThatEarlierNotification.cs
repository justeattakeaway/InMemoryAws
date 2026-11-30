// Translated from behavioral/sns__sqs/check_queue_subscribed_after_a_publish_never_receives_that_earlier_notification.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.queue-subscribed-after-a-publish-never-receives-that-earlier-notification</summary>
[Category("AwsEvaluationSuite")]
public sealed class QueueSubscribedAfterAPublishNeverReceivesThatEarlierNotification
{
    private const string Check = "queue-subscribed-after-a-publish-never-receives-that-earlier-notification";
    private const double DeliveryDeadlineS = 120.0;

    /// <summary>
    /// A standard topic fans out only to the subscriptions that exist at publish time: a queue
    /// subscribed afterwards receives the next publish but never the notification sent before it joined.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.queue-subscribed-after-a-publish-never-receives-that-earlier-notification")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var sqs = ctx.Sqs;
        var topic = await CreateTopic(ctx, "sim2real-scn-subtopic-", Check);
        var early = await CreateQueue(ctx, "sim2real-scn-subq-", Check, topic);
        var late = await CreateQueue(ctx, "sim2real-scn-subq-", Check, topic);
        await Subscribe(ctx, topic, early.Arn);

        // Positive control on the same wiring: the existing subscriber receives a publish; L is its latency.
        var before = new HashSet<string>();
        var earlySeen = new HashSet<string>();
        var started = FidelityTime.StartNew();
        while (!earlySeen.Overlaps(before))
        {
            Ensure(started.Elapsed.TotalSeconds <= DeliveryDeadlineS, $"the existing subscriber received none of {Py.Repr(SortedSet(before))}");
            before.Add((await sns.PublishAsync(new PublishRequest { TopicArn = topic, Message = FidelityContext.UniqueName("sim2real-before-") })).MessageId);
            earlySeen.UnionWith(await Ids(ctx, early.Url));
        }

        var latency = started.Elapsed.TotalSeconds;

        await Subscribe(ctx, topic, late.Arn);

        // The late subscriber is live: a fresh publish reaches both queues.
        var after = new HashSet<string>();
        var lateSeen = new HashSet<string>();
        var deadline = FidelityTime.StartNew();
        while (!lateSeen.Intersect(earlySeen).Intersect(after).Any())
        {
            Ensure(deadline.Elapsed.TotalSeconds <= DeliveryDeadlineS,
                $"no publish after the second Subscribe reached both queues; sent {Py.Repr(SortedSet(after))}, " +
                $"late queue saw {Py.Repr(SortedSet(lateSeen))}");
            after.Add((await sns.PublishAsync(new PublishRequest { TopicArn = topic, Message = FidelityContext.UniqueName("sim2real-after-") })).MessageId);
            earlySeen.UnionWith(await Ids(ctx, early.Url));
            lateSeen.UnionWith(await Ids(ctx, late.Url));
        }

        // Keep reading the late queue for at least 3x the control's latency before judging the absence.
        var window = Math.Max(10.0, 3.0 * latency);
        var hold = FidelityTime.StartNew();
        while (hold.Elapsed < TimeSpan.FromSeconds(window))
        {
            lateSeen.UnionWith(await Ids(ctx, late.Url));
        }

        Ensure(!lateSeen.Overlaps(before),
            $"the queue subscribed after {before.Count} earlier publish(es) received " +
            $"{Py.Repr(SortedSet(lateSeen.Intersect(before)))}; SNS delivers only to subscriptions present at publish time");
        Ensure(lateSeen.IsSubsetOf(after),
            $"the late queue received MessageIds nobody published after it subscribed: {Py.Repr(SortedSet(lateSeen.Except(after)))}");
        // Second independent observable: the queue's own depth, not just our receives, confirms nothing
        // from the earlier publishes is still sitting undelivered. The approximate counts settle
        // eventually, so poll them to zero, draining (and grading) whatever still arrives meanwhile.
        var settle = FidelityTime.StartNew();
        int depth;
        while (true)
        {
            var attrs = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest
            {
                QueueUrl = late.Url, AttributeNames = ["ApproximateNumberOfMessages", "ApproximateNumberOfMessagesNotVisible"],
            })).Attributes;
            depth = int.Parse(attrs["ApproximateNumberOfMessages"], CultureInfo.InvariantCulture) +
                    int.Parse(attrs["ApproximateNumberOfMessagesNotVisible"], CultureInfo.InvariantCulture);
            if (depth == 0 || settle.Elapsed.TotalSeconds > DeliveryDeadlineS)
            {
                break;
            }

            lateSeen.UnionWith(await Ids(ctx, late.Url));
        }

        Ensure(!lateSeen.Overlaps(before),
            $"the queue subscribed after {before.Count} earlier publish(es) received " +
            $"{Py.Repr(SortedSet(lateSeen.Intersect(before)))}; SNS delivers only to subscriptions present at publish time");
        Ensure(depth == 0, $"the late queue still reports depth {depth} after a {window:F0}s hold with nothing left to receive; expected 0");
    }

    /// <summary>The envelope MessageIds of one long-poll receive, its messages deleted.</summary>
    private static async Task<IEnumerable<string>> Ids(FidelityContext ctx, string url) =>
        (await ReceiveAndDelete(ctx, url, waitSeconds: 2, messageAttributeNames: ["All"])).Select(m => (string)JsonNode.Parse(m.Body)!["MessageId"]!);
}
