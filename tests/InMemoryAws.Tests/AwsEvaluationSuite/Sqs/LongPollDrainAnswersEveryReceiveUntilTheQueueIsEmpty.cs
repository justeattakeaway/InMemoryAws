// Translated from behavioral/sqs/check_long_poll_drain_answers_every_receive_until_the_queue_is_empty.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.long-poll-drain-answers-every-receive-until-the-queue-is-empty</summary>
[Category("AwsEvaluationSuite")]
public sealed class LongPollDrainAnswersEveryReceiveUntilTheQueueIsEmpty
{
    private const string Check = "long-poll-drain-answers-every-receive-until-the-queue-is-empty";
    private const int Backlog = 6;
    private const int LongWaitS = 20;
    private const int ClosingWaitS = 2;

    /// <summary>
    /// A long poll queries every server, so while visible messages remain each one-message receive
    /// returns one; draining a backlog takes exactly one receive per message, and only a drained
    /// queue answers empty.
    /// </summary>
    [Test]
    [DisplayName("sqs.long-poll-drain-answers-every-receive-until-the-queue-is-empty")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-lpdrain-"),
            Attributes = new() { ["VisibilityTimeout"] = "120" },
            Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));

        var bodies = Enumerable.Range(0, Backlog).Select(i => $"backlog-item-{i}-of-{Backlog}").ToList();
        var sent = await sqs.SendMessageBatchAsync(new SendMessageBatchRequest
        {
            QueueUrl = url,
            Entries = [.. bodies.Select((b, i) => new SendMessageBatchRequestEntry { Id = $"item{i}", MessageBody = b })],
        });
        Ensure((sent.Failed ?? []).Count == 0,
            $"the backlog batch had refused entries: [{string.Join(", ", (sent.Failed ?? []).Select(f => $"{f.Id}:{f.Code}"))}]");
        var sentIds = sent.Successful.Select(e => e.MessageId).ToHashSet(StringComparer.Ordinal);
        Ensure(sentIds.Count == Backlog, $"expected {Backlog} distinct message ids, got {sentIds.Count}");

        var received = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var attempt = 0; attempt < Backlog; attempt++)
        {
            var got = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 1, WaitTimeSeconds = LongWaitS,
            })).Messages ?? [];
            Ensure(got.Count == 1,
                $"long-poll receive {attempt + 1} of {Backlog} returned {got.Count} message(s) with " +
                $"{Backlog - attempt} still visible; a long poll answers with a message while one remains");
            var msg = got[0];
            Ensure(!received.ContainsKey(msg.MessageId),
                $"receive {attempt + 1} returned a message already received and deleted: body '{msg.Body}'");
            received[msg.MessageId] = msg.Body;
            await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = msg.ReceiptHandle });
        }

        Ensure(received.Keys.ToHashSet().SetEquals(sentIds),
            $"the drain received {received.Count} ids, {received.Keys.Count(sentIds.Contains)} of them sent ones; " +
            $"expected exactly the {Backlog} sent");
        var drained = received.Values.Order(StringComparer.Ordinal).ToList();
        var expected = bodies.Order(StringComparer.Ordinal).ToList();
        Ensure(drained.SequenceEqual(expected),
            $"drained bodies [{string.Join(", ", drained)}] differ from sent [{string.Join(", ", expected)}]");

        var closing = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
        {
            QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = ClosingWaitS,
        })).Messages ?? [];
        Ensure(closing.Count == 0,
            $"the drained queue still returned [{string.Join(", ", closing.Select(m => m.Body))}] after every message was deleted");
    }
}
