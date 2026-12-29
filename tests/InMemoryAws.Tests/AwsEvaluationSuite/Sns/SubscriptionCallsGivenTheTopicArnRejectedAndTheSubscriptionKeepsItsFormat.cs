// Translated from behavioral/sns/check_subscription_calls_given_the_topic_arn_rejected_and_the_subscription_keeps_its_format.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsShapedResources;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.subscription-calls-given-the-topic-arn-rejected-and-the-subscription-keeps-its-format</summary>
[Category("AwsEvaluationSuite")]
public sealed class SubscriptionCallsGivenTheTopicArnRejectedAndTheSubscriptionKeepsItsFormat
{
    private const string Label = "sns-subscription-call-topic-arn";

    /// <summary>
    /// Unsubscribe, GetSubscriptionAttributes and SetSubscriptionAttributes refuse a topic ARN in
    /// SubscriptionArn with InvalidParameter, while Unsubscribe given a subscription ARN removes it; the
    /// subscription survives, still gets enveloped notifications, and a real update switches it to raw.
    /// </summary>
    [Test]
    [DisplayName("sns.subscription-calls-given-the-topic-arn-rejected-and-the-subscription-keeps-its-format")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var tname = FidelityContext.UniqueName("sim2real-behav-sns-sct-");
        var topic = await TopicNamed(ctx, tname, Label);
        EnsureFullMatch(ArnPattern(ctx, "sns", tname), topic,
            $"CreateTopic should return the ARN of topic {Py.Repr(tname)} in this account and Region, got {Py.Repr(topic)}");
        var (url, queueArn) = await QueueFor(ctx, topic);
        var sub = await SubscribeShaped(ctx, topic, queueArn);
        var (_, spareQueueArn) = await QueueFor(ctx, topic);
        var spare = await SubscribeShaped(ctx, topic, spareQueueArn);
        Ensure(spare != sub, "subscriptions of two different queues should have distinct ARNs");

        const string accepted = "the call was expected to be refused but returned";
        var refused = new Dictionary<string, (string?, string?)>
        {
            ["Unsubscribe"] = await RefusedOr(accepted, () => sns.UnsubscribeAsync(new UnsubscribeRequest { SubscriptionArn = topic })),
            ["GetSubscriptionAttributes"] = await RefusedOr(accepted,
                () => sns.GetSubscriptionAttributesAsync(new GetSubscriptionAttributesRequest { SubscriptionArn = topic })),
            ["SetSubscriptionAttributes"] = await RefusedOr(accepted, () => sns.SetSubscriptionAttributesAsync(new SetSubscriptionAttributesRequest
            {
                SubscriptionArn = topic, AttributeName = "RawMessageDelivery", AttributeValue = "true",
            })),
        };
        var want = ("InvalidParameter", "Invalid parameter: SubscriptionId");
        Ensure(refused.Values.All(r => r == want), $"a topic ARN given as SubscriptionArn was answered {Py.Repr(refused)}");

        var attrs = await SubscriptionAttributes(ctx, sub);
        Ensure(attrs.GetValueOrDefault("RawMessageDelivery") == "false",
            $"the refused update must leave RawMessageDelivery false, read {Py.Repr(attrs.GetValueOrDefault("RawMessageDelivery"))}");

        // the legal neighbour of the refused Unsubscribe: the spare subscription's own ARN removes it
        await sns.UnsubscribeAsync(new UnsubscribeRequest { SubscriptionArn = spare });
        var budget = BoundedWait(ctx, floor: 5.0, cap: 60.0, reserve: 120.0);
        var started = FidelityTime.StartNew();
        var listed = await Listed(ctx, topic);
        while (listed.Contains(spare))
        {
            // a removal reaches the listing after a short propagation; poll to a deadline
            Ensure(started.Elapsed.TotalSeconds < budget, $"the unsubscribed spare was still listed after {budget:F0}s");
            await FidelityTime.Delay(TimeSpan.FromSeconds(2)); // fixed-wait: spacing between listing reads while the removal propagates
            listed = await Listed(ctx, topic);
        }

        Ensure(listed.Contains(sub), $"the refused Unsubscribe must leave the subscription listed: {listed.Count} listed");

        var mark = FidelityContext.UniqueName("sim2real-behav-sns-sc-msg-");
        await sns.PublishAsync(new PublishRequest { TopicArn = topic, Message = $"{mark}-enveloped" });
        var body = await AwaitBody(ctx, url, $"{mark}-enveloped");
        var envelope = JsonNode.Parse(body)!.AsObject();
        Ensure((Get(envelope, "Type"), Get(envelope, "Message")) == ("Notification", $"{mark}-enveloped"),
            $"after the refusals delivery should stay enveloped, got Type={Py.Repr(Get(envelope, "Type"))}");

        await sns.SetSubscriptionAttributesAsync(new SetSubscriptionAttributesRequest
        {
            SubscriptionArn = sub, AttributeName = "RawMessageDelivery", AttributeValue = "true",
        });
        var raw = $"{mark}-raw";
        budget = BoundedWait(ctx, floor: 10.0, cap: 120.0, reserve: 60.0);
        started = FidelityTime.StartNew();
        string? last = null;
        while (last != raw)
        {
            // the attribute change reaches delivery after a short propagation; republish until it has
            Ensure(started.Elapsed.TotalSeconds < budget,
                $"no raw delivery within {budget:F0}s of the real update; last body {Py.Repr(last)}");
            await sns.PublishAsync(new PublishRequest { TopicArn = topic, Message = raw });
            last = await AwaitBody(ctx, url, raw, budgetS: Math.Min(15.0, Math.Max(5.0, budget - started.Elapsed.TotalSeconds)));
        }
    }

    /// <summary>A tagged queue that admits deliveries from <paramref name="topicArn"/>; returns (url, arn).</summary>
    private static async Task<(string Url, string Arn)> QueueFor(FidelityContext ctx, string topicArn)
    {
        var qname = FidelityContext.UniqueName("sim2real-behav-sns-scq-");
        var (url, arn) = await QueueNamed(ctx, qname, Label, gone: ["AWS.SimpleQueueService.NonExistentQueue"],
            urlMessage: u => $"CreateQueue should return the URL of queue {Py.Repr(qname)} in this account, got {Py.Repr(u)}",
            arnMessage: a => $"the queue ARN should name queue {Py.Repr(qname)} in this account and Region, got {Py.Repr(a)}");
        await AllowTopic(ctx, url, arn, topicArn);
        return (url, arn);
    }

    /// <summary>Subscribes the queue to the topic and returns the shape-checked subscription ARN.</summary>
    private static async Task<string> SubscribeShaped(FidelityContext ctx, string topicArn, string queueArn)
    {
        var sub = await Subscribe(ctx, topicArn, queueArn);
        EnsureFullMatch($"{Regex.Escape(topicArn)}:[^:]+", sub,
            $"the subscription ARN should be the topic ARN followed by ':' and an id, got {Py.Repr(sub)}");
        return sub;
    }

    /// <summary>Every subscription ARN ListSubscriptionsByTopic returns for <paramref name="topicArn"/>, all pages.</summary>
    private static async Task<HashSet<string>> Listed(FidelityContext ctx, string topicArn) =>
        (await ByTopic(ctx, topicArn)).Select(s => s.SubscriptionArn).ToHashSet();

    /// <summary>The raw SQS body of the first message containing <paramref name="needle"/>; fails when none arrives.</summary>
    private static async Task<string> AwaitBody(FidelityContext ctx, string url, string needle, double budgetS = 90.0)
    {
        var budget = BoundedWait(ctx, floor: 5.0, cap: budgetS, reserve: 60.0);
        var started = FidelityTime.StartNew();
        while (started.Elapsed.TotalSeconds < budget)
        {
            var resp = await ctx.Sqs.ReceiveMessageAsync(new Amazon.SQS.Model.ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2,
            });
            foreach (var msg in resp.Messages ?? [])
            {
                await ctx.Sqs.DeleteMessageAsync(url, msg.ReceiptHandle);
                if (msg.Body.Contains(needle, StringComparison.Ordinal))
                {
                    return msg.Body;
                }
            }
        }

        throw Fail($"no message carrying {Py.Repr(needle)} reached the queue in {budget:F0}s");
    }
}
