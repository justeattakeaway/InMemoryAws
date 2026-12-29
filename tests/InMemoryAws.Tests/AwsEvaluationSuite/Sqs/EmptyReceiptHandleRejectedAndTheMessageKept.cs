// Translated from behavioral/sqs/check_empty_receipt_handle_rejected_and_the_message_kept.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SqsQueueProbes;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.empty-receipt-handle-rejected-and-the-message-kept</summary>
[Category("AwsEvaluationSuite")]
public sealed class EmptyReceiptHandleRejectedAndTheMessageKept
{
    private const string Check = "empty-receipt-handle-rejected-and-the-message-kept";

    /// <summary>
    /// An empty ReceiptHandle is refused as a missing parameter by DeleteMessage and
    /// ChangeMessageVisibility, fails alone inside the batch forms, and leaves the message in flight.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/APIReference/API_DeleteMessage.html
    /// </summary>
    [Test]
    [DisplayName("sqs.empty-receipt-handle-rejected-and-the-message-kept")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-emptyrh-");
        var url = await Create(ctx, sqs, name, Check);
        var off = PublishedQueueUrlMismatch(ctx, url, name);
        Ensure(off is null, $"CreateQueue returned a QueueUrl not of the queue's form: {off}");

        var sentId = (await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = "held-message" })).MessageId;
        Ensure(FullMatch(Uuid, sentId), $"SendMessage returned a MessageId that is not a UUID: '{sentId}'");
        List<Message> taken = [];
        var clock = FidelityTime.StartNew();
        while (taken.Count == 0)
        {
            Ensure(clock.Elapsed.TotalSeconds < 60, "the sent message was never received");
            taken = await Receive(sqs, url, wait: 2, visibility: 300);
        }

        Ensure(taken[0].MessageId == sentId, "the receive returned a message the check never sent");
        var handle = taken[0].ReceiptHandle;
        Ensure(IsHandle(handle),
            $"the receive returned a ReceiptHandle that is not a string of 1 to 1024 characters: length {handle?.Length}");
        const string missing = "The request must contain the parameter ReceiptHandle.";

        var got = await SqsFidelity.Refusal(() => sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = "" }));
        Ensure(got == ("MissingParameter", missing), $"DeleteMessage with an empty handle: {got}");
        got = await SqsFidelity.Refusal(() => sqs.ChangeMessageVisibilityAsync(
            new ChangeMessageVisibilityRequest { QueueUrl = url, ReceiptHandle = "", VisibilityTimeout = 0 }));
        Ensure(got == ("MissingParameter", missing), $"ChangeMessageVisibility with an empty handle: {got}");

        // The empty entry fails alone; its real sibling keeps the message hidden.
        var vis = await sqs.ChangeMessageVisibilityBatchAsync(new ChangeMessageVisibilityBatchRequest
        {
            QueueUrl = url,
            Entries =
            [
                new() { Id = "blank", ReceiptHandle = "", VisibilityTimeout = 0 },
                new() { Id = "real", ReceiptHandle = handle, VisibilityTimeout = 300 },
            ],
        });
        (string, string, string, bool?)[] blankFailed = [("blank", "ReceiptHandleIsInvalid", missing, true)];
        var failed = (vis.Failed ?? []).Select(f => (f.Id, f.Code, f.Message, f.SenderFault)).ToList();
        Ensure(failed.SequenceEqual(blankFailed), $"ChangeMessageVisibilityBatch failures were {Py.Repr(failed)}");
        var ok = (vis.Successful ?? []).Select(e => e.Id).ToList();
        Ensure(ok.SequenceEqual(["real"]), $"ChangeMessageVisibilityBatch successes were {SqsFidelity.Repr(ok)}");
        await Settles(sqs, url, ("0", "1"), "after the refused empty handles the message must stay in flight");

        var gone = await sqs.DeleteMessageBatchAsync(new DeleteMessageBatchRequest
        {
            QueueUrl = url, Entries = [new() { Id = "blank", ReceiptHandle = "" }, new() { Id = "real", ReceiptHandle = handle }],
        });
        failed = (gone.Failed ?? []).Select(f => (f.Id, f.Code, f.Message, f.SenderFault)).ToList();
        Ensure(failed.SequenceEqual(blankFailed), $"DeleteMessageBatch failures were {Py.Repr(failed)}");
        ok = (gone.Successful ?? []).Select(e => e.Id).ToList();
        Ensure(ok.SequenceEqual(["real"]), $"DeleteMessageBatch successes were {SqsFidelity.Repr(ok)}");
        await Settles(sqs, url, ("0", "0"), "the real handle's delete must remove the message");
    }

    /// <summary>Poll the approximate (visible, in flight) counts until they read <paramref name="want"/>.</summary>
    private static async Task Settles(AmazonSQSClient sqs, string url, (string, string) want, string what)
    {
        var clock = FidelityTime.StartNew();
        var got = await SqsFidelity.Counts(sqs, url);
        while (got != want)
        {
            Ensure(clock.Elapsed.TotalSeconds < 60, $"{what}: counts stayed {got}, expected {want}");
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
            got = await SqsFidelity.Counts(sqs, url);
        }
    }
}
