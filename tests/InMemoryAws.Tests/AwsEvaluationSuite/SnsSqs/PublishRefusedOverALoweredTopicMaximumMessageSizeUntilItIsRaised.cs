// Translated from behavioral/sns__sqs/check_publish_refused_over_a_lowered_topic_maximum_message_size_until_it_is_raised.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using System.Text;
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.publish-refused-over-a-lowered-topic-maximum-message-size-until-it-is-raised</summary>
[Category("AwsEvaluationSuite")]
public sealed class PublishRefusedOverALoweredTopicMaximumMessageSizeUntilItIsRaised
{
    private const string Check = "publish-refused-over-a-lowered-topic-maximum-message-size-until-it-is-raised";
    private const int Lowered = 2048;
    private const int Raised = 4096;

    /// <summary>
    /// Publish is bounded by the topic's MaximumMessageSize, not the 256 KiB default: at 2048 a
    /// 2048-byte body is delivered and 2049 bytes are refused and never delivered, and once the
    /// attribute is raised the identical 2049-byte publish is accepted and delivered.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.publish-refused-over-a-lowered-topic-maximum-message-size-until-it-is-raised")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var sqs = ctx.Sqs;
        var marker = FidelityContext.UniqueName("sim2real-sns-lowmax-");

        var topic = (await sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = marker, Attributes = new() { ["MaximumMessageSize"] = Lowered.ToString(CultureInfo.InvariantCulture) },
            Tags = [new() { Key = "sim2real", Value = Check }],
        })).TopicArn;
        ctx.OnCleanup(Teardown(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = topic }), "NotFound"));
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = marker, Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(url), QueueGone));
        var queueArn = await QueueArn(ctx, url);
        await AllowTopic(ctx, url, queueArn, topic);
        var sub = await Subscribe(ctx, topic, queueArn, new() { ["RawMessageDelivery"] = "true" });
        await Confirmed(sns, sub);

        var attrs = (await sns.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = topic })).Attributes;
        Ensure(attrs.GetValueOrDefault("MaximumMessageSize") == Lowered.ToString(CultureInfo.InvariantCulture),
            $"the topic was created with MaximumMessageSize {Lowered}, it reads {Py.Repr(attrs.GetValueOrDefault("MaximumMessageSize"))}");

        var atLimit = Body($"{marker}-at-", Lowered);
        var over = Body($"{marker}-over-", Lowered + 1);
        Ensure((Encoding.UTF8.GetByteCount(atLimit), Encoding.UTF8.GetByteCount(over)) == (Lowered, Lowered + 1),
            $"body sizes were {Encoding.UTF8.GetByteCount(atLimit)} and {Encoding.UTF8.GetByteCount(over)}");

        var accepted = await sns.PublishAsync(new PublishRequest { TopicArn = topic, Message = atLimit });
        Ensure(LowercaseUuid.IsMatch(accepted.MessageId ?? ""),
            $"a {Lowered}-byte body on a topic capped at {Lowered} must be accepted, got {Py.Repr(accepted.MessageId)}");
        var got = await Refusal(() => sns.PublishAsync(new PublishRequest { TopicArn = topic, Message = over }));
        Ensure(got == ("InvalidParameter", "Invalid parameter: Message too long"),
            $"a {Lowered + 1}-byte body on a topic capped at {Lowered} must be refused " +
            $"InvalidParameter 'Invalid parameter: Message too long', got {Py.Repr(got)}");

        var stray = new List<string>();
        var latency = await AwaitBody(ctx, url, atLimit, 120.0, stray);
        var window = Math.Max(10.0, 3 * latency);
        var deadline = FidelityTime.StartNew();
        while (deadline.Elapsed < TimeSpan.FromSeconds(window))
        {
            stray.AddRange(await Collect(ctx, url));
        }

        Ensure(stray.Count == 0,
            $"the refused publish must deliver nothing; within {window:F0}s the queue received " +
            $"bodies of sizes {Py.Repr(stray.Select(b => b.Length).ToList())}");
        var depth = await Depth(ctx, url);
        Ensure(depth == (0, 0),
            "after the refused publish the queue must hold no message, visible or in flight; " +
            $"it reports (visible, in flight) ('{depth.Item1}', '{depth.Item2}')");

        await sns.SetTopicAttributesAsync(new SetTopicAttributesRequest
        {
            TopicArn = topic, AttributeName = "MaximumMessageSize", AttributeValue = Raised.ToString(CultureInfo.InvariantCulture),
        });
        attrs = (await sns.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = topic })).Attributes;
        Ensure(attrs.GetValueOrDefault("MaximumMessageSize") == Raised.ToString(CultureInfo.InvariantCulture),
            $"MaximumMessageSize must read {Raised} after it is raised, got {Py.Repr(attrs.GetValueOrDefault("MaximumMessageSize"))}");
        var retried = await sns.PublishAsync(new PublishRequest { TopicArn = topic, Message = over });
        Ensure(LowercaseUuid.IsMatch(retried.MessageId ?? ""),
            $"the same {Lowered + 1}-byte body must be accepted once the cap is {Raised}, got {Py.Repr(retried.MessageId)}");
        await AwaitBody(ctx, url, over, 120.0, []);
    }

    /// <summary>An ASCII body of exactly <paramref name="size"/> bytes that starts with <paramref name="tag"/>.</summary>
    private static string Body(string tag, int size) => (tag + new string('#', size))[..size];

    /// <summary>One long-poll receive; every body it yields is deleted and returned.</summary>
    private static async Task<List<string>> Collect(FidelityContext ctx, string url) =>
        (await ReceiveAndDelete(ctx, url, waitSeconds: 2)).Select(m => m.Body).ToList();

    /// <summary>Seconds until <paramref name="body"/> arrives on the queue; everything else received lands in <paramref name="seen"/>.</summary>
    private static async Task<double> AwaitBody(FidelityContext ctx, string url, string body, double budgetS, List<string> seen)
    {
        var start = FidelityTime.StartNew();
        while (true)
        {
            foreach (var got in await Collect(ctx, url))
            {
                if (got == body)
                {
                    return start.Elapsed.TotalSeconds;
                }

                seen.Add(got);
            }

            Ensure(start.Elapsed.TotalSeconds <= budgetS,
                $"a {body.Length}-byte body never reached the subscribed queue in {budgetS}s; {seen.Count} other bodies arrived");
        }
    }

    /// <summary>Poll until the queue subscription is no longer pending confirmation.</summary>
    private static async Task Confirmed(Amazon.SimpleNotificationService.AmazonSimpleNotificationServiceClient sns, string sub, double budgetS = 60.0)
    {
        var deadline = FidelityTime.StartNew();
        while (true)
        {
            var pending = (await sns.GetSubscriptionAttributesAsync(new GetSubscriptionAttributesRequest { SubscriptionArn = sub })).Attributes
                .GetValueOrDefault("PendingConfirmation");
            if (pending == "false")
            {
                return;
            }

            Ensure(deadline.Elapsed.TotalSeconds <= budgetS, $"the queue subscription stayed PendingConfirmation={Py.Repr(pending)}");
            await FidelityTime.Delay(TimeSpan.FromSeconds(1.0));
        }
    }
}
