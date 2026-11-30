// Translated from behavioral/sns__sqs/check_publish_one_byte_over_topic_maximum_message_size_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.publish-one-byte-over-topic-maximum-message-size-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PublishOneByteOverTopicMaximumMessageSizeRejected
{
    private const string Check = "publish-one-byte-over-topic-maximum-message-size-rejected";
    private const int TopicLimit = 1024;

    /// <summary>
    /// A topic's MaximumMessageSize bounds Publish: a body of exactly that size is delivered, one
    /// byte more is refused and never reaches the subscriber, and raising the limit admits it.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.publish-one-byte-over-topic-maximum-message-size-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;

        var topic = await CreateTopic(ctx, "sim2real-sns-maxsz-", Check,
            attributes: new() { ["MaximumMessageSize"] = TopicLimit.ToString(System.Globalization.CultureInfo.InvariantCulture) });
        var (url, queueArn) = await CreateQueue(ctx, "sim2real-sqs-maxsz-", Check, topic);
        await Subscribe(ctx, topic, queueArn, new() { ["RawMessageDelivery"] = "true" });

        var fits = new string('f', TopicLimit);
        await sns.PublishAsync(new PublishRequest { TopicArn = topic, Message = fits });
        var latency = await AwaitBody(ctx, url, fits);

        var tooBig = new string('o', TopicLimit + 1);
        var got = await Refusal(() => sns.PublishAsync(new PublishRequest { TopicArn = topic, Message = tooBig }));
        Ensure(got == ("InvalidParameter", "Invalid parameter: Message too long"),
            $"a {TopicLimit + 1}-byte publish to a {TopicLimit}-byte topic: unexpected refusal {Py.Repr(got)}");
        // Absence is held for three times the delivery latency just measured on the same wiring.
        var leaked = (await CollectFor(ctx, url, Math.Max(10.0, 3 * latency))).Where(b => b == tooBig).ToList();
        Ensure(leaked.Count == 0, $"the refused {TopicLimit + 1}-byte message was delivered {leaked.Count} time(s)");

        await sns.SetTopicAttributesAsync(new SetTopicAttributesRequest
        {
            TopicArn = topic, AttributeName = "MaximumMessageSize", AttributeValue = (2 * TopicLimit).ToString(System.Globalization.CultureInfo.InvariantCulture),
        });
        var now = (await sns.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = topic })).Attributes.GetValueOrDefault("MaximumMessageSize");
        Ensure(now == (2 * TopicLimit).ToString(System.Globalization.CultureInfo.InvariantCulture), $"MaximumMessageSize read back as {Py.Repr(now)} after raising it");
        await sns.PublishAsync(new PublishRequest { TopicArn = topic, Message = tooBig });
        await AwaitBody(ctx, url, tooBig);
    }

    /// <summary>Bodies of the messages one short receive returns, deleted as they are read.</summary>
    private static async Task<List<string>> DrainBodies(FidelityContext ctx, string url) =>
        (await ReceiveAndDelete(ctx, url, waitSeconds: 2)).Select(m => m.Body).ToList();

    /// <summary>Seconds until <paramref name="want"/> arrives on <paramref name="url"/>; raises naming what came instead.</summary>
    private static async Task<double> AwaitBody(FidelityContext ctx, string url, string want, double budgetS = 90.0)
    {
        var start = FidelityTime.StartNew();
        var seen = new List<string>();
        while (start.Elapsed.TotalSeconds < budgetS)
        {
            var bodies = await DrainBodies(ctx, url);
            if (bodies.Contains(want))
            {
                return start.Elapsed.TotalSeconds;
            }

            seen.AddRange(bodies.Select(b => b[..Math.Min(40, b.Length)]));
        }

        throw Fail($"a {want.Length}-byte message never reached the queue in {budgetS}s; saw {Py.Repr(seen)}");
    }

    /// <summary>Every body received over <paramref name="windowS"/> seconds.</summary>
    private static async Task<List<string>> CollectFor(FidelityContext ctx, string url, double windowS)
    {
        var deadline = FidelityTime.StartNew();
        var seen = new List<string>();
        while (deadline.Elapsed < TimeSpan.FromSeconds(windowS))
        {
            seen.AddRange(await DrainBodies(ctx, url));
        }

        return seen;
    }
}
