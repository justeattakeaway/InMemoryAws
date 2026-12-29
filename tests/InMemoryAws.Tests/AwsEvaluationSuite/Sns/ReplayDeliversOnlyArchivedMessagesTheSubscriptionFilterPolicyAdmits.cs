// Translated from behavioral/sns/check_replay_delivers_only_archived_messages_the_subscription_filter_policy_admits.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsCheckSteps;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.replay-delivers-only-archived-messages-the-subscription-filter-policy-admits</summary>
[Category("AwsEvaluationSuite")]
public sealed class ReplayDeliversOnlyArchivedMessagesTheSubscriptionFilterPolicyAdmits
{
    private const string Scenario = "sns-replay-filtered";

    /// <summary>
    /// A replay sends a new subscription only the archived messages its FilterPolicy admits: the
    /// filtered queue gets the red message and never the blue one an unfiltered replay twin receives.
    /// Reference: https://docs.aws.amazon.com/sns/latest/dg/message-archiving-and-replay-subscriber.html
    /// </summary>
    [Test]
    [DisplayName("sns.replay-delivers-only-archived-messages-the-subscription-filter-policy-admits")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var name = FidelityContext.UniqueName("sim2real-rpf-") + ".fifo";
        var topic = await CreateTopicNamed(ctx, name, Scenario, new() { ["FifoTopic"] = "true", ["ArchivePolicy"] = """{"MessageRetentionPeriod": "1"}""" });
        StopArchivingAtEnd(ctx, topic);
        Ensure(topic == $"arn:aws:sns:{ctx.Region}:{ctx.Account}:{name}", $"TopicArn {Py.Repr(topic)}");
        var start = await ArchiveStart(ctx, topic);

        async Task Publish(string body, string colour) => await sns.PublishAsync(new PublishRequest
        {
            TopicArn = topic, Message = body, MessageGroupId = "palette", MessageDeduplicationId = body,
            MessageAttributes = new() { ["colour"] = StringAttribute(colour) },
        });

        var (red, blue) = (FidelityContext.UniqueName("sim2real-red-"), FidelityContext.UniqueName("sim2real-blue-"));
        await Publish(red, "red");
        await Publish(blue, "blue");

        var replay = $$"""{"PointType": "Timestamp", "StartingPoint": "{{start}}"}""";

        async Task<(string Sub, string Url)> Replaying(string tag, Dictionary<string, string> extra)
        {
            var (url, qarn) = await ReplayFifoQueue(ctx, $"sim2real-rpf-{tag}-", Scenario, topic);
            var sub = await Subscribe(ctx, topic, qarn, new(extra) { ["RawMessageDelivery"] = "true", ["ReplayPolicy"] = replay });
            Ensure(sub.StartsWith(topic + ":", StringComparison.Ordinal), $"SubscriptionArn {Py.Repr(sub)} is not under the topic");
            return (sub, url);
        }

        var filtered = await Replaying("filtered", new() { ["FilterPolicy"] = """{"colour": ["red"]}""" });
        var all = await Replaying("all", []);

        var seen = new Dictionary<string, List<string>> { ["filtered"] = [], ["all"] = [] };
        var clock = FidelityTime.StartNew();
        while (!(seen["all"].Contains(red) && seen["all"].Contains(blue) && seen["filtered"].Contains(red)))
        {
            if (Past(clock, 180))
            {
                throw Fail($"the replays did not deliver within 180s: {Py.Repr(seen)}");
            }

            seen["filtered"].AddRange(await TakeBodies(ctx, filtered.Url, waitSeconds: 2));
            seen["all"].AddRange(await TakeBodies(ctx, all.Url, waitSeconds: 2));
        }

        foreach (var (tag, sub) in new[] { ("filtered", filtered.Sub), ("all", all.Sub) })
        {
            await ReadUntilDone(() => SubscriptionAttribute(ctx, sub, "ReplayStatus"), v => v == "Completed", 120, $"ReplayStatus of the {tag} replay");
        }

        // A live red message in the same group arrives after every archived one in FIFO order, so
        // once it is seen nothing archived is still on its way to the filtered queue.
        var live = FidelityContext.UniqueName("sim2real-live-");
        await Publish(live, "red");
        clock = FidelityTime.StartNew();
        while (!seen["filtered"].Contains(live))
        {
            if (Past(clock, 120))
            {
                throw Fail($"the live red message never reached the filtered queue: {Py.Repr(seen)}");
            }

            seen["filtered"].AddRange(await TakeBodies(ctx, filtered.Url, waitSeconds: 2));
        }

        Ensure(!seen["filtered"].Contains(blue), $"the replay delivered the blue message the filter policy excludes: {Py.Repr(seen["filtered"])}");
        Ensure(seen["filtered"].ToHashSet().SetEquals([red, live]),
            $"the filtered queue received {Py.Repr(seen["filtered"])}, expected only {Py.Repr(new[] { red, live })}");
    }
}
