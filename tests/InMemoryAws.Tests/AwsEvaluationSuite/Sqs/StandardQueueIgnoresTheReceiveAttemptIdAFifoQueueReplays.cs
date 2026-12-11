// Translated from behavioral/sqs/check_standard_queue_ignores_the_receive_attempt_id_a_fifo_queue_replays.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.standard-queue-ignores-the-receive-attempt-id-a-fifo-queue-replays</summary>
[Category("AwsEvaluationSuite")]
public sealed class StandardQueueIgnoresTheReceiveAttemptIdAFifoQueueReplays
{
    private const string Check = "standard-queue-ignores-the-receive-attempt-id-a-fifo-queue-replays";
    private const string Token = "attempt-1";
    private static readonly string LongToken = new('t', 129);

    /// <summary>
    /// ReceiveRequestAttemptId applies only to FIFO queues: a standard queue neither replays a batch
    /// for a repeated token nor validates it, while a FIFO twin replays the batch and refuses a
    /// 129-character token.
    /// </summary>
    [Test]
    [DisplayName("sqs.standard-queue-ignores-the-receive-attempt-id-a-fifo-queue-replays")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var stdUrl = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-attstd-"), Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(stdUrl));
        var fifoUrl = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-attfifo-") + ".fifo",
            Attributes = new() { ["FifoQueue"] = "true" },
            Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(fifoUrl));

        async Task<ReceiveMessageResponse> Receive(string url, string token) =>
            await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 10,
                VisibilityTimeout = 120, ReceiveRequestAttemptId = token,
            });

        // Standard queue: the repeated token reads the next visible message, not the first batch.
        await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = stdUrl, MessageBody = "std-first" });
        var first = await Receive(stdUrl, Token);
        Ensure(Bodies(first).SequenceEqual(["std-first"]), $"first standard receive got {Show(first)}");
        await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = stdUrl, MessageBody = "std-second" });
        var again = await Receive(stdUrl, Token);
        Ensure(Bodies(again).SequenceEqual(["std-second"]),
            $"a repeated token on a standard queue returned {Show(again)}; expected the newly " +
            "sent message, since the in-flight one is hidden and no batch is replayed");
        var unchecked_ = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
        {
            QueueUrl = stdUrl, WaitTimeSeconds = 1, ReceiveRequestAttemptId = LongToken,
        });
        Ensure(Bodies(unchecked_).Count == 0,
            $"with both messages in flight a standard receive returned {Show(unchecked_)}");

        // FIFO twin: the same sequence replays the first batch for the repeated token.
        await sqs.SendMessageAsync(new SendMessageRequest
        {
            QueueUrl = fifoUrl, MessageBody = "fifo-first", MessageGroupId = "g1", MessageDeduplicationId = "d1",
        });
        var batch = await Receive(fifoUrl, Token);
        Ensure(Bodies(batch).SequenceEqual(["fifo-first"]), $"first FIFO receive got {Show(batch)}");
        await sqs.SendMessageAsync(new SendMessageRequest
        {
            QueueUrl = fifoUrl, MessageBody = "fifo-second", MessageGroupId = "g2", MessageDeduplicationId = "d2",
        });
        var replay = await Receive(fifoUrl, Token);
        Ensure(Bodies(replay).SequenceEqual(["fifo-first"]),
            $"a repeated token on a FIFO queue returned {Show(replay)}, not the replayed batch");

        var (result, error) = await FidelityContext.Capture(() => sqs.ReceiveMessageAsync(new ReceiveMessageRequest
        {
            QueueUrl = fifoUrl, WaitTimeSeconds = 1, ReceiveRequestAttemptId = LongToken,
        }));
        if (error is null)
        {
            throw Fail($"expected ReceiveMessage to be refused, but it answered {Show(result!)}");
        }

        var got = (error.Code, error.Message);
        var want = ("InvalidParameterValue",
            $"Value {LongToken} for parameter ReceiveRequestAttemptId is invalid. Reason: " +
            "ReceiveRequestAttemptId can only include alphanumeric and punctuation characters. " +
            "1 to 128 in length.");
        Ensure(got == want, $"129-character token on FIFO answered {got}, expected {want}");

        var fresh = await Receive(fifoUrl, "attempt-2");
        Ensure(Bodies(fresh).SequenceEqual(["fifo-second"]),
            $"a fresh token on the FIFO queue returned {Show(fresh)}, expected the other group");
    }

    private static List<string> Bodies(ReceiveMessageResponse resp) => [.. (resp.Messages ?? []).Select(m => m.Body)];

    private static string Show(ReceiveMessageResponse resp) => $"[{string.Join(", ", Bodies(resp).Select(b => $"'{b}'"))}]";
}
