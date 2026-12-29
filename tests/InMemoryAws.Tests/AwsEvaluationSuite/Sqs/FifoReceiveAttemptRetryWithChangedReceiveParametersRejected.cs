// Translated from behavioral/sqs/check_fifo_receive_attempt_retry_with_changed_receive_parameters_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SqsQueueProbes;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.fifo-receive-attempt-retry-with-changed-receive-parameters-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoReceiveAttemptRetryWithChangedReceiveParametersRejected
{
    private const string Check = "fifo-receive-attempt-retry-with-changed-receive-parameters-rejected";

    /// <summary>
    /// A FIFO receive retried under the same ReceiveRequestAttemptId must repeat its parameters: a
    /// retry asking for more messages or another visibility timeout is refused and takes nothing,
    /// while the identical retry keeps replaying the original message.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/APIReference/API_ReceiveMessage.html
    /// </summary>
    [Test]
    [DisplayName("sqs.fifo-receive-attempt-retry-with-changed-receive-parameters-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-attparam-") + ".fifo";
        var url = await Create(ctx, sqs, name, Check, new()
        {
            ["FifoQueue"] = "true", ["ContentBasedDeduplication"] = "true", ["VisibilityTimeout"] = "600",
        });
        Ensure(new Uri(url).AbsolutePath == $"/{ctx.Account}/{name}", $"CreateQueue answered the URL '{url}'");

        var sentIds = new Dictionary<string, string>();
        foreach (var body in new[] { "first-in-group", "second-in-group" })
        {
            var sent = await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = body, MessageGroupId = "orders" });
            sentIds[body] = MessageId(sent.MessageId, $"the SendMessage of '{body}'");
        }

        var attempt = FidelityContext.UniqueName("attempt-");
        var first = One(await Receive(sqs, url, max: 1, attempt: attempt), "the first receive");
        var handle = first.ReceiptHandle;
        Ensure(IsHandle(handle), $"receipt handle was '{handle}'");
        Ensure(first.Body == "first-in-group", $"the group head came back as '{first.Body}'");
        Ensure(MessageId(first.MessageId, "the first receive") == sentIds["first-in-group"],
            "the group head's first receive did not carry the id SendMessage returned");

        var replay = One(await Receive(sqs, url, max: 1, attempt: attempt), "the identical retry");
        Ensure(replay.MessageId == first.MessageId, $"the identical retry returned '{replay.Body}', not a replay of the group head");

        var want = AttemptRefused(attempt);
        var got = await SqsFidelity.Refusal(() => Receive(sqs, url, max: 10, attempt: attempt), "expected the retry to be refused, but it succeeded");
        Ensure(got == want, $"the retry asking for 10 messages answered {got}, expected {want}");
        got = await SqsFidelity.Refusal(() => Receive(sqs, url, max: 1, visibility: 30, attempt: attempt), "expected the retry to be refused, but it succeeded");
        Ensure(got == want, $"the retry with VisibilityTimeout=30 answered {got}, expected {want}");

        var again = One(await Receive(sqs, url, max: 1, attempt: attempt), "the identical retry after the refusals");
        Ensure(again.MessageId == first.MessageId,
            "after the refused retries the identical retry no longer replayed the original receive");

        // The refused retries handed out nothing: once the head is deleted, its successor arrives
        // on its first receive.
        await Delete(sqs, url, again);
        var nxt = One(await Receive(sqs, url, max: 10, wait: 5, system: ["ApproximateReceiveCount"]), "the receive after deleting the head");
        Ensure(nxt.Body == "second-in-group", $"the next message was '{nxt.Body}'");
        var nxtId = MessageId(nxt.MessageId, "the successor's receive");
        Ensure(nxtId == sentIds["second-in-group"], "the successor's receive did not carry the id SendMessage returned");
        var count = nxt.Attributes["ApproximateReceiveCount"];
        Ensure(count == "1", $"the successor's receive count was '{count}'; a refused retry took it");
        await Delete(sqs, url, nxt);
    }
}
