// Translated from behavioral/sqs/check_queue_that_is_its_own_dead_letter_queue_keeps_an_exhausted_message_receivable.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.queue-that-is-its-own-dead-letter-queue-keeps-an-exhausted-message-receivable</summary>
[Category("AwsEvaluationSuite")]
public sealed partial class QueueThatIsItsOwnDeadLetterQueueKeepsAnExhaustedMessageReceivable
{
    private const string Check = "queue-that-is-its-own-dead-letter-queue-keeps-an-exhausted-message-receivable";
    private const string Body = "retry me in place";
    private const int Receives = 4;

    [GeneratedRegex("^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$")]
    private static partial Regex Uuid();

    /// <summary>
    /// A queue whose redrive policy names itself keeps a message past maxReceiveCount: the same
    /// message keeps arriving, its receive count keeps rising, and it names the queue as its source.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/SQSDeveloperGuide/sqs-dead-letter-queues.html
    /// </summary>
    [Test]
    [DisplayName("sqs.queue-that-is-its-own-dead-letter-queue-keeps-an-exhausted-message-receivable")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-selfdlq-"), Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(SqsFidelity.DropQueue(sqs, url));
        var arn = await SqsFidelity.QueueArn(sqs, url);
        var policy = SqsFidelity.RedrivePolicy(arn, 1);
        await sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest { QueueUrl = url, Attributes = new() { ["RedrivePolicy"] = policy } });
        var stored = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["RedrivePolicy"] })).Attributes["RedrivePolicy"];
        Ensure(JsonNode.DeepEquals(JsonNode.Parse(stored), JsonNode.Parse(policy)), $"self redrive policy read back as {stored}");

        var sent = await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = Body });
        Ensure(sent.MessageId is not null && Uuid().IsMatch(sent.MessageId), $"SendMessage returned MessageId '{sent.MessageId}', not a UUID");

        List<int> counts = [];
        Message? last = null;
        for (var i = 0; i < Receives; i++)
        {
            var got = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, WaitTimeSeconds = 5, VisibilityTimeout = 0, MessageSystemAttributeNames = ["All"],
            })).Messages ?? [];
            Ensure(got.Count == 1, $"receive {counts.Count + 1} returned {got.Count} message(s); counts so far [{string.Join(", ", counts)}]");
            last = got[0];
            Ensure(last.MessageId == sent.MessageId, $"receive {counts.Count + 1} returned a different MessageId '{last.MessageId}'");
            Ensure(last.Body == Body, $"receive {counts.Count + 1} returned body '{last.Body}'");
            counts.Add(int.Parse(last.Attributes["ApproximateReceiveCount"], System.Globalization.CultureInfo.InvariantCulture));
        }

        Ensure(counts.SequenceEqual(counts.Distinct().Order()) && counts[^1] >= Receives,
            $"receive counts [{string.Join(", ", counts)}] did not keep rising past maxReceiveCount 1");
        var source = last!.Attributes.GetValueOrDefault("DeadLetterQueueSourceArn");
        Ensure(source == arn, $"the exhausted message names source '{source}', expected '{arn}'");
        await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = last.ReceiptHandle });

        // The approximate counters settle after a delete; poll them to empty within a bound.
        var budget = Math.Min(120, Math.Max(ctx.TimeLeftSeconds - 30, 5));
        var deadline = FidelityTime.StartNew();
        (string, string) left;
        while ((left = await SqsFidelity.Counts(sqs, url)) != ("0", "0") && deadline.Elapsed.TotalSeconds < budget)
        {
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        Ensure(left == ("0", "0"), $"queue (visible, in flight) after the delete read {left}");
        var after = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, WaitTimeSeconds = 5 })).Messages ?? [];
        Ensure(after.Count == 0, $"{after.Count} message(s) remained after deleting the only one");
    }
}
