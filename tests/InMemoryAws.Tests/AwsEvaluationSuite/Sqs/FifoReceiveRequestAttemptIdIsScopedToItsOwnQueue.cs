// Translated from behavioral/sqs/check_fifo_receive_request_attempt_id_is_scoped_to_its_own_queue.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SqsQueueProbes;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.fifo-receive-request-attempt-id-is-scoped-to-its-own-queue</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoReceiveRequestAttemptIdIsScopedToItsOwnQueue
{
    private const string Check = "fifo-receive-request-attempt-id-is-scoped-to-its-own-queue";

    /// <summary>
    /// One ReceiveRequestAttemptId used on two FIFO queues is two attempts: each queue hands out its
    /// own message, and a retry on either queue replays that queue's own batch, not the other's.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/APIReference/API_ReceiveMessage.html
    /// </summary>
    [Test]
    [DisplayName("sqs.fifo-receive-request-attempt-id-is-scoped-to-its-own-queue")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var stem = FidelityContext.UniqueName("sim2real-behav-attscope-");
        var urls = new List<(string Side, string Url)>();
        foreach (var side in new[] { "east", "west" })
        {
            var qname = $"{stem}-{side}.fifo";
            var url = await Create(ctx, sqs, qname, Check, new() { ["FifoQueue"] = "true", ["VisibilityTimeout"] = "300" });
            UrlOk(ctx, url, qname);
            urls.Add((side, url));
        }

        var sent = new Dictionary<string, (string Id, string Body)>();
        foreach (var (side, url) in urls)
        {
            var body = $"{side}-only:{stem}";
            var mid = (await sqs.SendMessageAsync(new SendMessageRequest
            {
                QueueUrl = url, MessageBody = body, MessageGroupId = "g", MessageDeduplicationId = $"{side}-1",
            })).MessageId;
            sent[side] = (IdOk(mid), body);
        }

        Ensure(sent["east"].Id != sent["west"].Id, "the two queues answered one MessageId");

        var attempt = $"shared-attempt-{stem[^12..]}";
        var first = new List<(string Side, List<(string Id, string Body, string Handle)> Got)>();
        foreach (var (side, url) in urls)
        {
            first.Add((side, await Take(sqs, url, attempt)));
        }

        foreach (var (side, got) in first)
        {
            var pairs = got.Select(m => (m.Id, m.Body)).ToList();
            Ensure(pairs.SequenceEqual([sent[side]]),
                $"receiving {side} under the shared attempt id returned {Py.Repr(pairs)}, expected only {sent[side]}");
        }

        var latest = new Dictionary<string, string>();
        foreach (var (side, url) in Enumerable.Reverse(urls))
        {
            var retry = await Take(sqs, url, attempt);
            var pairs = retry.Select(m => (m.Id, m.Body)).ToList();
            Ensure(pairs.SequenceEqual([sent[side]]),
                $"retrying the attempt on {side} returned {Py.Repr(pairs)}, " +
                $"expected that queue's first batch [{sent[side]}] replayed");
            latest[side] = retry[0].Handle;
        }

        foreach (var (side, url) in urls)
        {
            await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = latest[side] });
        }
    }

    /// <summary>(MessageId, Body, ReceiptHandle) of each message one receive under <paramref name="attempt"/> returns.</summary>
    private static async Task<List<(string Id, string Body, string Handle)>> Take(AmazonSQSClient sqs, string url, string attempt) =>
        (await Receive(sqs, url, max: 10, wait: 2, attempt: attempt))
            .Select(m => (IdOk(m.MessageId), m.Body, HandleOk(m.ReceiptHandle))).ToList();
}
