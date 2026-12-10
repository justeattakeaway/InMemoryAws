// Translated from behavioral/sqs/check_one_second_call_wait_overrides_twenty_second_queue_wait.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.one-second-call-wait-overrides-twenty-second-queue-wait</summary>
[Category("AwsEvaluationSuite")]
public sealed class OneSecondCallWaitOverridesTwentySecondQueueWait
{
    private const int QueueWaitS = 20;
    private const int CeilingS = 10;

    /// <summary>
    /// On a queue whose receive wait is 20 s, a ReceiveMessage WaitTimeSeconds of 1 returns
    /// promptly: the empty queue answers empty within 10 s, then the 1 s poll delivers a sent message.
    /// </summary>
    [Test]
    [DisplayName("sqs.one-second-call-wait-overrides-twenty-second-queue-wait")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        // The original raises botocore's read timeout to 60 s; the in-memory client has none to raise.
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-waitoverride-");
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = name,
            Attributes = new() { ["ReceiveMessageWaitTimeSeconds"] = $"{QueueWaitS}" },
            Tags = new() { ["sim2real"] = "receive-wait-override" },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));

        var attrs = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest
        {
            QueueUrl = url, AttributeNames = ["ReceiveMessageWaitTimeSeconds"],
        })).Attributes;
        Ensure(attrs.Count == 1 && attrs.GetValueOrDefault("ReceiveMessageWaitTimeSeconds") == $"{QueueWaitS}",
            $"the queue's receive wait read back as {{{string.Join(", ", attrs.Select(kv => $"'{kv.Key}': '{kv.Value}'"))}}}, expected {QueueWaitS}");

        var started = FidelityTime.StartNew();
        var empty = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, WaitTimeSeconds = 1 })).Messages ?? [];
        var elapsed = started.Elapsed.TotalSeconds;
        Ensure(empty.Count == 0, $"an empty queue returned messages: [{string.Join(", ", empty.Select(m => m.Body))}]");

        // elapsed-bound: a poll held for the queue's 20 s wait cannot answer within 10 s, while a
        // 1 s poll leaves 9 s for the round trip, so a slow but correct target still passes.
        Ensure(elapsed < CeilingS,
            $"the 1 s receive on an empty queue took {elapsed:F1}s, past {CeilingS}s, so it " +
            $"waited for the queue's {QueueWaitS}s receive wait instead of its own");

        var body = $"override-{name[^8..]}";
        var sent = (await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = body })).MessageId;
        List<Message> msgs = [];
        for (var i = 0; i < 5; i++)
        {
            msgs = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, WaitTimeSeconds = 1 })).Messages ?? [];
            if (msgs.Count > 0)
            {
                break;
            }
        }

        Ensure(msgs.Select(m => (m.MessageId, m.Body)).SequenceEqual([(sent, body)]),
            $"a 1 s long poll after the send returned [{string.Join(", ", msgs.Select(m => m.Body))}], " +
            $"expected only '{body}'");
    }
}
