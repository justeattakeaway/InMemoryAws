// Translated from behavioral/sqs/check_standard_queue_ignores_a_reused_receive_request_attempt_id.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.standard-queue-ignores-a-reused-receive-request-attempt-id</summary>
[Category("AwsEvaluationSuite")]
public sealed class StandardQueueIgnoresAReusedReceiveRequestAttemptId
{
    private const string Check = "standard-queue-ignores-a-reused-receive-request-attempt-id";
    private const string Attempt = "attempt-reused-on-a-standard-queue";

    /// <summary>
    /// On a standard queue ReceiveRequestAttemptId has no deduplicating effect: a second receive
    /// under the same id delivers the other message instead of replaying the in-flight one.
    /// </summary>
    [Test]
    [DisplayName("sqs.standard-queue-ignores-a-reused-receive-request-attempt-id")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-stdattempt-"), Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));

        var sent = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var body in new[] { "standard-first", "standard-second" })
        {
            sent[(await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = body })).MessageId] = body;
        }

        Ensure(sent.Count == 2, $"two sends returned {sent.Count} distinct MessageIds");

        var first = await ReceiveWithAttempt(sqs, url, ctx);
        var second = await ReceiveWithAttempt(sqs, url, ctx);
        Ensure(sent.ContainsKey(first.MessageId) && sent.ContainsKey(second.MessageId),
            $"received bodies '{first.Body}' and '{second.Body}' were not the ones sent");
        Ensure(first.MessageId != second.MessageId,
            $"the reused attempt id replayed '{first.Body}' instead of delivering the other message");
        Ensure(new HashSet<string> { first.Body, second.Body }.SetEquals(sent.Values),
            $"bodies '{first.Body}', '{second.Body}' do not match the sent pair");

        foreach (var msg in new[] { first, second })
        {
            await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = msg.ReceiptHandle });
        }

        List<string> names = ["ApproximateNumberOfMessages", "ApproximateNumberOfMessagesNotVisible"];
        var deadline = FidelityTime.StartNew();
        while (true)
        {
            var attrs = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = names })).Attributes;
            var counts = (attrs.GetValueOrDefault(names[0]), attrs.GetValueOrDefault(names[1]));
            if (counts == ("0", "0"))
            {
                break;
            }

            if (deadline.Elapsed > TimeSpan.FromSeconds(90.0))
            {
                throw Fail($"queue counters never reached (visible 0, in flight 0): {counts}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>Receive one message under the fixed attempt id, hiding it; raise if none arrives.</summary>
    private static async Task<Message> ReceiveWithAttempt(AmazonSQSClient sqs, string url, FidelityContext ctx)
    {
        var left = ctx.TimeLeftSeconds;
        var deadline = FidelityTime.StartNew();
        var limit = TimeSpan.FromSeconds(Math.Max(5.0, Math.Min(40.0, left - 10.0)));
        while (deadline.Elapsed < limit)
        {
            var got = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 1, WaitTimeSeconds = 2, VisibilityTimeout = 120,
                ReceiveRequestAttemptId = Attempt,
            })).Messages ?? [];
            if (got.Count > 0)
            {
                return got[0];
            }
        }

        throw Fail("no message was received under the reused attempt id");
    }
}
