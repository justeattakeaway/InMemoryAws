// Translated from behavioral/sqs/check_fifo_invalid_retry_under_a_live_dedup_id_rejected_and_original_kept.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.fifo-invalid-retry-under-a-live-dedup-id-rejected-and-original-kept</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoInvalidRetryUnderALiveDedupIdRejectedAndOriginalKept
{
    private const string Check = "fifo-invalid-retry-under-a-live-dedup-id-rejected-and-original-kept";
    private static readonly string[] GoneCodes = ["AWS.SimpleQueueService.NonExistentQueue", "QueueDoesNotExist"];
    private const string XmlChars = "#x9 | #xA | #xD | [#x20-#xD7FF] | [#xE000-#xFFFD] | [#x10000-#x10FFFF]";

    /// <summary>
    /// A FIFO retry whose body holds a character outside the XML set is refused even though its
    /// dedup id is already live; the valid retry beside it is absorbed and one original copy stays.
    /// </summary>
    [Test]
    [DisplayName("sqs.fifo-invalid-retry-under-a-live-dedup-id-rejected-and-original-kept")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-badretry-") + ".fifo";
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = name, Attributes = new() { ["FifoQueue"] = "true" }, Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(url), GoneCodes));

        var body = $"payload-{name}";
        SendMessageRequest Common(string messageBody) => new()
        {
            QueueUrl = url, MessageGroupId = "accounts", MessageDeduplicationId = "txn-1", MessageBody = messageBody,
        };
        var accepted = await sqs.SendMessageAsync(Common(body));

        var got = await Refusal(() => sqs.SendMessageAsync(Common("pay\0load")));
        var want = ("InvalidMessageContents",
            "Invalid binary character '#x0' was found in the message body, the set of allowed " +
            $"characters is {XmlChars}.");
        Ensure(got == want, $"invalid retry under a live dedup id gave {got}, expected {want}");

        var neighbour = await sqs.SendMessageAsync(Common(body));
        Ensure(neighbour.MessageId == accepted.MessageId,
            $"valid retry returned MessageId '{neighbour.MessageId}', expected the original");

        var seen = await Collect(sqs, url);
        Ensure(seen.Select(m => m.Body).SequenceEqual([body]),
            $"queue held [{string.Join(", ", seen.Select(m => m.Body))}], expected only the original '{body}'");
        Ensure(seen[0].MessageId == accepted.MessageId, "the kept message is not the original send");
    }

    /// <summary>(code, message) of the error <paramref name="fn"/> raises; a success fails with what it returned.</summary>
    private static async Task<(string? Code, string? Message)> Refusal<T>(Func<Task<T>> fn)
        where T : class
    {
        var (resp, error) = await FidelityContext.Capture(fn);
        if (error is not null)
        {
            return (error.Code, error.Message);
        }

        throw Fail($"the retry was expected to be refused but was accepted: {resp}");
    }

    /// <summary>Receive and delete until two consecutive empty long polls; returns the messages seen.</summary>
    private static async Task<List<Message>> Collect(AmazonSQSClient sqs, string url, double budgetS = 60.0)
    {
        List<Message> seen = [];
        var misses = 0;
        var deadline = FidelityTime.StartNew();
        while (misses < 2)
        {
            if (deadline.Elapsed.TotalSeconds > budgetS)
            {
                throw Fail($"queue still non-empty after {budgetS}s; {seen.Count} read");
            }

            var msgs = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2 })).Messages ?? [];
            misses = msgs.Count > 0 ? 0 : misses + 1;
            foreach (var msg in msgs)
            {
                seen.Add(msg);
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = msg.ReceiptHandle });
            }
        }

        return seen;
    }

    private static Func<Task> Teardown(Func<Task> undo, params string[] notFound)
        => async () =>
        {
            var error = await FidelityContext.CaptureError(undo);
            if (error is not null && !notFound.Contains(error.Code))
            {
                throw error.Exception;
            }
        };
}
