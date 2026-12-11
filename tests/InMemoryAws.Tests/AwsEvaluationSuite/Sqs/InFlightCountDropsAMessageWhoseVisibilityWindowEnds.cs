// Translated from behavioral/sqs/check_in_flight_count_drops_a_message_whose_visibility_window_ends.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using System.Globalization;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.in-flight-count-drops-a-message-whose-visibility-window-ends</summary>
[Category("AwsEvaluationSuite")]
public sealed class InFlightCountDropsAMessageWhoseVisibilityWindowEnds
{
    private const string Check = "in-flight-count-drops-a-message-whose-visibility-window-ends";
    private const string HeldBody = "held-for-ten-minutes";
    private const string BriefBody = "held-for-five-seconds";

    /// <summary>
    /// A received, undeleted message counts in ApproximateNumberOfMessagesNotVisible only until its
    /// visibility window ends: then it counts as visible and is redelivered, while a sibling with a
    /// longer window stays counted in flight, and deleting both empties both counters.
    /// </summary>
    [Test]
    [DisplayName("sqs.in-flight-count-drops-a-message-whose-visibility-window-ends")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-inflight-"), Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));

        await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = HeldBody });
        var held = await ReceiveOne(ctx, sqs, url, 600);
        Ensure(held.Body == HeldBody, $"first receive returned '{held.Body}', expected '{HeldBody}'");
        await Settle(ctx, sqs, url, (0, 1), "with one message received and not deleted");

        await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = BriefBody });
        var brief = await ReceiveOne(ctx, sqs, url, 5);
        Ensure(brief.Body == BriefBody, $"second receive returned '{brief.Body}', expected '{BriefBody}'");

        // The brief message's window lapses with no call on it; only its count moves.
        await Settle(ctx, sqs, url, (1, 1), "after the five-second window ended");

        var again = await ReceiveOne(ctx, sqs, url, 600);
        Ensure(again.Body == BriefBody, $"redelivery returned '{again.Body}'; only '{BriefBody}' left its window");
        var count = again.Attributes?.GetValueOrDefault("ApproximateReceiveCount");
        Ensure(count == "2", $"the redelivered message reported ApproximateReceiveCount '{count}'");
        await Settle(ctx, sqs, url, (0, 2), "with both messages back in flight");

        foreach (var msg in new[] { held, again })
        {
            await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = msg.ReceiptHandle });
        }

        await Settle(ctx, sqs, url, (0, 0), "after deleting both in-flight messages");
    }

    private static TimeSpan Until(FidelityContext ctx, double capS) => TimeSpan.FromSeconds(Math.Max(5.0, Math.Min(capS, ctx.TimeLeftSeconds - 15.0)));

    /// <summary>Poll (visible, in flight) until it reads ``want``; raise naming the last read.</summary>
    private static async Task Settle(FidelityContext ctx, AmazonSQSClient sqs, string url, (int, int) want, string when)
    {
        var deadline = FidelityTime.StartNew();
        var limit = Until(ctx, 90);
        while (true)
        {
            var attrs = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest
            {
                QueueUrl = url, AttributeNames = ["ApproximateNumberOfMessages", "ApproximateNumberOfMessagesNotVisible"],
            })).Attributes;
            var got = (int.Parse(attrs["ApproximateNumberOfMessages"], CultureInfo.InvariantCulture),
                int.Parse(attrs["ApproximateNumberOfMessagesNotVisible"], CultureInfo.InvariantCulture));
            if (got == want)
            {
                return;
            }

            if (deadline.Elapsed > limit)
            {
                throw Fail($"{when}: (visible, in flight) stayed {got}, expected {want}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>The next message received with ``visibility_s``; raises if none arrives in time.</summary>
    private static async Task<Message> ReceiveOne(FidelityContext ctx, AmazonSQSClient sqs, string url, int visibilityS)
    {
        var deadline = FidelityTime.StartNew();
        var limit = Until(ctx, 60);
        while (true)
        {
            var msgs = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url,
                MaxNumberOfMessages = 1,
                WaitTimeSeconds = 5,
                VisibilityTimeout = visibilityS,
                MessageSystemAttributeNames = ["ApproximateReceiveCount"],
            })).Messages ?? [];
            if (msgs.Count > 0)
            {
                return msgs[0];
            }

            if (deadline.Elapsed > limit)
            {
                throw Fail($"no message was received with VisibilityTimeout={visibilityS}");
            }
        }
    }
}
