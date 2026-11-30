// Translated from behavioral/sns__sqs/check_archive_replay_marks_each_replayed_notification.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json;
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.archive-replay-marks-each-replayed-notification</summary>
[Category("AwsEvaluationSuite")]
public sealed class ArchiveReplayMarksEachReplayedNotification
{
    private const string Check = "archive-replay-marks-each-replayed-notification";

    /// <summary>
    /// A subscription replaying a FIFO topic's archive receives the archived message with
    /// Replayed true, then a message published after the replay without it.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.archive-replay-marks-each-replayed-notification")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var topic = await CreateTopic(ctx, "sim2real-behav-sns-replayed-", Check, fifo: true,
            attributes: new() { ["ArchivePolicy"] = new JsonObject { ["MessageRetentionPeriod"] = "1" }.ToJsonString() });
        var (url, arn) = await CreateQueueForTopics(ctx, "sim2real-behav-sns-replayed-q-", Check, [topic], fifo: true);
        var archived = FidelityContext.UniqueName("sim2real-archived-");
        await sns.PublishAsync(new PublishRequest { TopicArn = topic, Message = archived, MessageGroupId = "g", MessageDeduplicationId = "d-archived" });
        var start = (await sns.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = topic })).Attributes["BeginningArchiveTime"];
        var sub = await Subscribe(ctx, topic, arn, new()
        {
            ["ReplayPolicy"] = new JsonObject { ["PointType"] = "Timestamp", ["StartingPoint"] = start }.ToJsonString(),
        });

        var first = await ReceiveUntil(ctx, url, seen => seen.Count > 0);
        Ensure(first.Count > 0, "the archived message was never replayed to the new subscription");
        var envelope = JsonNode.Parse(first[0].Body)!.AsObject();
        Ensure(Get(envelope, "Message") == archived, $"the first delivery was {Repr(envelope)}");
        Ensure(Get(envelope, "Replayed") == "true", $"a replayed notification must carry Replayed=true; got {Repr(envelope)}");

        var deadline = FidelityTime.StartNew();
        while ((await sns.GetSubscriptionAttributesAsync(new GetSubscriptionAttributesRequest { SubscriptionArn = sub })).Attributes.GetValueOrDefault("ReplayStatus") != "Completed")
        {
            Ensure(deadline.Elapsed < TimeSpan.FromSeconds(120), "the replay never reported ReplayStatus Completed");
            await FidelityTime.Delay(TimeSpan.FromSeconds(3));
        }

        var live = FidelityContext.UniqueName("sim2real-live-");
        await sns.PublishAsync(new PublishRequest { TopicArn = topic, Message = live, MessageGroupId = "g", MessageDeduplicationId = "d-live" });
        var later = (await ReceiveUntil(ctx, url, seen => seen.Count > 0)).Select(m => JsonNode.Parse(m.Body)!.AsObject()).ToList();
        Ensure(later.Select(e => Get(e, "Message")).SequenceEqual([live]), $"after the replay the queue received {Py.Repr(later.Select(Repr).ToList())}");
        Ensure(later[0]["Replayed"] is null, $"a live notification is not replayed; got {Repr(later[0])}");
    }

    private static string Repr(JsonObject envelope) => Py.Repr(JsonDocument.Parse(envelope.ToJsonString()).RootElement);
}
