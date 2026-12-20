// Translated from behavioral/sns/check_publish_to_a_topic_and_a_phone_number_refused_and_never_delivered.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Globalization;
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.publish-to-a-topic-and-a-phone-number-refused-and-never-delivered</summary>
[Category("AwsEvaluationSuite")]
public sealed class PublishToATopicAndAPhoneNumberRefusedAndNeverDelivered
{
    private const string Check = "publish-to-a-topic-and-a-phone-number-refused-and-never-delivered";

    // A simulator-range number; SNS refuses the request before any SMS is attempted.
    private const string Phone = "+15555550142";

    /// <summary>
    /// Publish naming both a topic and a phone number is refused, and the topic's queue never
    /// receives that message, while the same body addressed to the topic alone is delivered.
    /// </summary>
    [Test]
    [DisplayName("sns.publish-to-a-topic-and-a-phone-number-refused-and-never-delivered")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;

        var topicArn = (await sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = FidelityContext.UniqueName("sim2real-behav-sns-dest-"), Tags = [new() { Key = "sim2real", Value = Check }],
        })).TopicArn;
        ctx.OnCleanup(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = topicArn }));

        // The queue's policy lets sns.amazonaws.com send for this topic only.
        var (queueUrl, queueArn) = await CreateQueue(ctx, "sim2real-behav-sns-destq-", Check, topicArn);

        await Subscribe(ctx, topicArn, queueArn, new() { ["RawMessageDelivery"] = "true" });

        var refusedBody = $"both-destinations-{Guid.NewGuid()}";
        var (code, message) = await Refusal(() => sns.PublishAsync(new PublishRequest
        {
            TopicArn = topicArn, PhoneNumber = Phone, Message = refusedBody,
        }));
        Ensure(code == "InvalidParameter", $"a topic plus a phone number was refused as {Py.Repr(code)}");
        const string expected = "Invalid parameter: TopicArn Reason: Both TopicArn and PhoneNumber specified. " +
                                "Use only one or the other.";
        Ensure(message == expected, $"refusal message was {Py.Repr(message)}, expected {Py.Repr(expected)}");

        var seen = new List<string>();
        var controlBody = $"topic-only-control-{Guid.NewGuid()}";
        await sns.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = controlBody });
        var latency = await WaitFor(ctx, queueUrl, controlBody, seen);

        // "Never delivered" has no completion event to wait on, so absence is held for three times
        // the control's measured delivery latency on the same subscription, then confirmed twice.
        var window = TimeSpan.FromSeconds(Math.Max(10.0, 3 * latency));
        var deadline = FidelityTime.StartNew();
        while (deadline.Elapsed < window)
        {
            seen.AddRange(await Drain(ctx, queueUrl));
        }

        Ensure(!seen.Contains(refusedBody), $"the refused publish was delivered anyway; the queue received {Py.Repr(seen)}");
        Ensure(seen.ToHashSet().SetEquals([controlBody]), $"expected only the control at the queue, got {Py.Repr(seen)}");
        await AssertQueueEmpty(ctx, queueUrl);

        var resent = await sns.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = refusedBody });
        Ensure(!string.IsNullOrEmpty(resent.MessageId), $"the same body to the topic alone was not accepted: {resent.MessageId}");
        var after = new List<string>();
        await WaitFor(ctx, queueUrl, refusedBody, after);
        Ensure(after.ToHashSet().SetEquals([refusedBody]), $"after resending to the topic alone the queue got {Py.Repr(after)}");
    }

    /// <summary>Bodies of the messages one receive returns, each deleted once read.</summary>
    private static async Task<List<string>> Drain(FidelityContext ctx, string url) =>
        (await ReceiveAndDelete(ctx, url, waitSeconds: 2)).Select(m => m.Body).ToList();

    /// <summary>Seconds until <paramref name="body"/> arrives at the queue; every body read on the way lands in <paramref name="seen"/>.</summary>
    private static async Task<double> WaitFor(FidelityContext ctx, string url, string body, List<string> seen, double budgetS = 90.0)
    {
        var start = FidelityTime.StartNew();
        while (!seen.Contains(body))
        {
            if (start.Elapsed.TotalSeconds > budgetS)
            {
                throw Fail($"{Py.Repr(body)} never reached the queue in {budgetS}s; saw {Py.Repr(seen)}");
            }

            seen.AddRange(await Drain(ctx, url));
        }

        return start.Elapsed.TotalSeconds;
    }

    /// <summary>The queue's own counters settle at no visible and no in-flight message.</summary>
    private static async Task AssertQueueEmpty(FidelityContext ctx, string url, double budgetS = 60.0)
    {
        string[] names = ["ApproximateNumberOfMessages", "ApproximateNumberOfMessagesNotVisible"];
        var left = ctx.TimeLeftSeconds;
        var deadline = FidelityTime.StartNew();
        var budget = Math.Min(budgetS, Math.Max(left - 30.0, 5.0));
        while (true)
        {
            var attrs = (await ctx.Sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = [.. names] })).Attributes;
            var counts = names.ToDictionary(n => n, n => int.Parse(attrs[n], CultureInfo.InvariantCulture));
            if (counts.Values.All(v => v == 0))
            {
                return;
            }

            if (deadline.Elapsed.TotalSeconds > budget)
            {
                throw Fail($"the queue still counts messages after the drain: {Py.Repr(counts)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
