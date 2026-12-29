// Translated from behavioral/sns/check_replay_ending_point_withholds_messages_archived_after_it.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Globalization;
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsCheckSteps;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.replay-ending-point-withholds-messages-archived-after-it</summary>
[Category("AwsEvaluationSuite")]
public sealed class ReplayEndingPointWithholdsMessagesArchivedAfterIt
{
    private const string Scenario = "sns-replay-ending-point";

    /// <summary>
    /// A ReplayPolicy with an EndingPoint replays only archived messages published up to that
    /// instant: the message before it is redelivered and the one published after it is not.
    /// Reference: https://docs.aws.amazon.com/sns/latest/dg/message-archiving-and-replay-subscriber.html
    /// </summary>
    [Test]
    [DisplayName("sns.replay-ending-point-withholds-messages-archived-after-it")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var name = FidelityContext.UniqueName("sim2real-rpe-") + ".fifo";
        var topic = await CreateTopicNamed(ctx, name, Scenario, new() { ["FifoTopic"] = "true", ["ArchivePolicy"] = """{"MessageRetentionPeriod": "1"}""" });
        StopArchivingAtEnd(ctx, topic);
        Ensure(topic == $"arn:aws:sns:{ctx.Region}:{ctx.Account}:{name}", $"TopicArn {Py.Repr(topic)}");
        var start = await ArchiveStart(ctx, topic);

        // A live subscriber reads the Timestamp SNS gave each message, so the ending point is set
        // from the service's own clock rather than the caller's.
        var (liveUrl, liveArn) = await ReplayFifoQueue(ctx, "sim2real-rpe-live-", Scenario, topic);
        var liveSub = await Subscribe(ctx, topic, liveArn);
        Ensure(liveSub.StartsWith(topic + ":", StringComparison.Ordinal), $"SubscriptionArn {Py.Repr(liveSub)} is not under the topic");

        async Task Publish(string body) => await sns.PublishAsync(new PublishRequest
        {
            TopicArn = topic, Message = body, MessageGroupId = "ledger", MessageDeduplicationId = body,
        });

        async Task<JsonObject> PublishSeen(string body)
        {
            await Publish(body);
            var got = new List<JsonObject>();
            return (await ReadUntilDone(async () =>
            {
                got.AddRange(await Envelopes(ctx, liveUrl));
                return got.FirstOrDefault(e => Get(e, "Message") == body);
            }, e => e is not null, 120, $"live delivery of {Py.Repr(body)}"))!;
        }

        // A new subscription joins the delivery path shortly after Subscribe returns, so warm-up
        // messages are published until one reaches the live queue; each is archived as well.
        var warmups = new List<string>();
        var seenLive = new List<JsonObject>();
        var clock = FidelityTime.StartNew();
        while (!seenLive.Any(e => warmups.Contains(Get(e, "Message")!)))
        {
            if (Past(clock, 120))
            {
                throw Fail($"no warm-up message reached the live queue in 120s: {Py.Repr(warmups)}");
            }

            warmups.Add(FidelityContext.UniqueName("sim2real-warm-"));
            await Publish(warmups[^1]);
            for (var i = 0; i < 5; i++)
            {
                seenLive.AddRange(await Envelopes(ctx, liveUrl));
            }
        }

        var early = FidelityContext.UniqueName("sim2real-early-");
        var earlyEnv = await PublishSeen(early);
        var ending = Stamp((string)earlyEnv["Timestamp"]!) + TimeSpan.FromSeconds(1);

        // Puts the second publish clearly after the ending point on the service's clock.
        await FidelityTime.Delay(TimeSpan.FromSeconds(3));
        var late = FidelityContext.UniqueName("sim2real-late-");
        var lateEnv = await PublishSeen(late);
        var stop = ending.ToString(TimestampFormat, CultureInfo.InvariantCulture);
        Ensure(Stamp((string)lateEnv["Timestamp"]!) > ending,
            $"the second message's Timestamp {Py.Repr((string)lateEnv["Timestamp"]!)} is not after {stop}");

        var (replayUrl, replayArn) = await ReplayFifoQueue(ctx, "sim2real-rpe-replay-", Scenario, topic);
        var policy = $$"""{"PointType": "Timestamp", "StartingPoint": "{{start}}", "EndingPoint": "{{stop}}"}""";
        var sub = await Subscribe(ctx, topic, replayArn, new() { ["ReplayPolicy"] = policy });
        Ensure(sub.StartsWith(topic + ":", StringComparison.Ordinal), $"SubscriptionArn {Py.Repr(sub)} is not under the topic");

        var bodies = new List<string>();
        HashSet<string> expected = [early, .. warmups];
        await ReadUntilDone(async () =>
        {
            bodies.AddRange(await EnvelopeMessages(ctx, replayUrl));
            return expected.IsSubsetOf(bodies);
        }, done => done, 180, "replay of the message published before the ending point");
        await ReadUntilDone(() => SubscriptionAttribute(ctx, sub, "ReplayStatus"), v => v == "Completed", 120, "ReplayStatus of the bounded replay");

        // The early message and the late one share a group, so FIFO order would have put the late
        // one right behind the early one; a further read window catches a late arrival too.
        var window = FidelityTime.StartNew();
        while (window.Elapsed < TimeSpan.FromSeconds(20))
        {
            bodies.AddRange(await EnvelopeMessages(ctx, replayUrl));
        }

        Ensure(!bodies.Contains(late), $"the replay delivered the message published after its EndingPoint: {Py.Repr(bodies)}");
        Ensure(bodies.ToHashSet().SetEquals(expected),
            $"the bounded replay delivered {Py.Repr(bodies)}, expected {Py.Repr(SortedSet(expected))}");
        var stored = await SubscriptionAttribute(ctx, sub, "ReplayPolicy") ?? "{}";
        Ensure(SameJson(stored, policy), $"ReplayPolicy read back as {stored}, not {policy}");
    }

    private static DateTimeOffset Stamp(string text)
    {
        Ensure(TryStamp(text, out var stamp), $"time data {Py.Repr(text)} does not match format '%Y-%m-%dT%H:%M:%S.%fZ'");
        return stamp;
    }
}
