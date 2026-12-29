// Translated from behavioral/sns/check_publish_naming_a_subscription_arn_rejected_and_never_delivered.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.RegularExpressions;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsCheckSteps;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.publish-naming-a-subscription-arn-rejected-and-never-delivered</summary>
[Category("AwsEvaluationSuite")]
public sealed class PublishNamingASubscriptionArnRejectedAndNeverDelivered
{
    private const string Label = "sns-publish-to-subscription-arn";

    /// <summary>
    /// Publish takes a topic or endpoint ARN, never a subscription ARN: naming one as TargetArn or
    /// TopicArn is refused InvalidParameter and nothing reaches the subscriber, which the topic serves.
    /// </summary>
    [Test]
    [DisplayName("sns.publish-naming-a-subscription-arn-rejected-and-never-delivered")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var tname = FidelityContext.UniqueName("sim2real-behav-sns-pst-");
        var topic = await CreateTopicNamed(ctx, tname, Label);
        Ensure(IsArnOf(ctx, "sns", tname, topic),
            $"CreateTopic should return the ARN of topic {Py.Repr(tname)} in this account and Region, got {Py.Repr(topic)}");
        var (url, queueArn) = await QueueShouldBeNamed(ctx, "sim2real-behav-sns-psq-", Label, topic);
        var sub = await Subscribe(ctx, topic, queueArn);
        Ensure(FullMatch($"{Regex.Escape(topic)}:[^:]+", sub),
            $"the subscription ARN should be the topic ARN followed by ':' and an id, got {Py.Repr(sub)}");

        var mark = FidelityContext.UniqueName("sim2real-behav-sns-pst-msg-");
        var control = $"{mark}-control";
        var got = await Refusal(() => sns.PublishAsync(new PublishRequest { TargetArn = sub, Message = $"{mark}-target" }), PublishRepr);
        Ensure(got == ("InvalidParameter", $"Invalid parameter: TargetArn Reason: {sub} is not valid to publish to"),
            $"Publish with a subscription ARN as TargetArn answered {Py.Repr(got)}");
        got = await Refusal(() => sns.PublishAsync(new PublishRequest { TopicArn = sub, Message = $"{mark}-topic" }), PublishRepr);
        Ensure(got == ("InvalidParameter", "Invalid parameter: Topic Name"),
            $"Publish with a subscription ARN as TopicArn answered {Py.Repr(got)}");
        var resp = await sns.PublishAsync(new PublishRequest { TopicArn = topic, Message = control });
        Ensure(FullMatch(UuidPattern, resp.MessageId), $"the control publish should return a UUID MessageId, got {Py.Repr(resp.MessageId)}");

        var start = FidelityTime.StartNew();
        var budget = Within(ctx, 5.0, 90.0, 60.0);
        var seen = new HashSet<string>();
        while (!seen.Contains(control))
        {
            if (Past(start, budget))
            {
                throw Fail($"after {Seconds(budget)}s the queue still lacks {Py.Repr(new[] { control })}");
            }

            seen.UnionWith(await EnvelopeMessages(ctx, url));
        }

        var latency = start.Elapsed.TotalSeconds;

        // Keep reading past the control's measured delivery time so a refused publish arriving late is seen.
        var hold = FidelityTime.StartNew();
        while (hold.Elapsed.TotalSeconds < Math.Max(10.0, 3 * latency))
        {
            seen.UnionWith(await EnvelopeMessages(ctx, url));
        }

        Ensure(seen.SetEquals([control]),
            $"only the control should reach the subscriber; it also got {Py.Repr(SortedSet(seen.Where(b => b != control)))}");
        var topicOf = await SubscriptionAttribute(ctx, sub, "TopicArn");
        var endpoint = await SubscriptionAttribute(ctx, sub, "Endpoint");
        Ensure((topicOf, endpoint) == (topic, queueArn),
            "the subscription should still join this topic to this queue, got " +
            $"TopicArn match={Py.Repr(topicOf == topic)}, Endpoint match={Py.Repr(endpoint == queueArn)}");
    }
}
