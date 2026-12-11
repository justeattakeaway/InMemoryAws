// Translated from behavioral/sqs/check_fifo_deleted_head_visibility_change_rejected_and_group_stays_open.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.fifo-deleted-head-visibility-change-rejected-and-group-stays-open</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoDeletedHeadVisibilityChangeRejectedAndGroupStaysOpen
{
    private const int HoldS = 120;
    private static readonly List<string> SysAttrs = ["ApproximateReceiveCount", "MessageGroupId"];

    /// <summary>
    /// ChangeMessageVisibility with a deleted FIFO head's receipt handle is refused, and the refusal
    /// neither revives the head nor re-locks its group: the successor is served next.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/APIReference/API_ChangeMessageVisibility.html
    /// </summary>
    [Test]
    [DisplayName("sqs.fifo-deleted-head-visibility-change-rejected-and-group-stays-open")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("fifo-gone-") + ".fifo";
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = name,
            Attributes = new()
            {
                ["FifoQueue"] = "true",
                ["ContentBasedDeduplication"] = "true",
                ["VisibilityTimeout"] = HoldS.ToString(System.Globalization.CultureInfo.InvariantCulture),
            },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(
            () => sqs.DeleteQueueAsync(url),
            "AWS.SimpleQueueService.NonExistentQueue",
            "QueueDoesNotExist"));

        const string group = "ledger";
        const string headBody = "ledger-entry-1", nextBody = "ledger-entry-2";
        foreach (var body in new[] { headBody, nextBody })
        {
            await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = body, MessageGroupId = group });
        }

        var head = await TakeOne(sqs, url, "the group head");
        Ensure(head.Body == headBody, $"the first receive should be '{headBody}', got '{head.Body}'");
        var handle = head.ReceiptHandle;

        // The legal neighbour: the same call on the head while it is still in flight.
        await sqs.ChangeMessageVisibilityAsync(new ChangeMessageVisibilityRequest { QueueUrl = url, ReceiptHandle = handle, VisibilityTimeout = HoldS });

        await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = handle });
        var got = await Refusal(() => sqs.ChangeMessageVisibilityAsync(new ChangeMessageVisibilityRequest
        {
            QueueUrl = url, ReceiptHandle = handle, VisibilityTimeout = 0,
        }));
        var (code, message) = got;
        Ensure(code == "InvalidParameterValue",
            $"visibility change on the deleted head: expected InvalidParameterValue, got {got}");
        const string reason = "Message does not exist or is not available for visibility timeout change";
        Ensure(message.Contains(reason, StringComparison.Ordinal),
            $"visibility change on the deleted head: '{reason}' not in '{message}'");

        var successor = await TakeOne(sqs, url, "the successor after the head's delete");
        Ensure(successor.MessageId != head.MessageId, $"the refused change revived the deleted head '{headBody}'");
        Ensure(successor.Body == nextBody, $"the group should serve '{nextBody}' next, got '{successor.Body}'");
        Ensure(successor.Attributes["ApproximateReceiveCount"] == "1",
            "the successor should be on its first receive, got " +
            $"'{successor.Attributes.GetValueOrDefault("ApproximateReceiveCount")}'");

        // The identical call with a live handle succeeds and hands the successor back.
        await sqs.ChangeMessageVisibilityAsync(new ChangeMessageVisibilityRequest
        {
            QueueUrl = url, ReceiptHandle = successor.ReceiptHandle, VisibilityTimeout = 0,
        });
        var back = await TakeOne(sqs, url, "the released successor");
        Ensure(back.MessageId == successor.MessageId, $"releasing the successor should return it, got '{back.Body}'");
        Ensure(back.Attributes["ApproximateReceiveCount"] == "2",
            "the released successor should count 2 receives, got " +
            $"'{back.Attributes.GetValueOrDefault("ApproximateReceiveCount")}'");
        await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = back.ReceiptHandle });
    }

    /// <summary>(code, message) of the error <paramref name="fn"/> raises; an unexpected success fails instead.</summary>
    private static async Task<(string? Code, string Message)> Refusal<T>(Func<Task<T>> fn)
        where T : class
    {
        var (result, error) = await FidelityContext.Capture(fn);
        if (error is not null)
        {
            return (error.Code, error.Message ?? "");
        }

        throw Fail($"expected a refusal, but the call succeeded: {result}");
    }

    /// <summary>Long-poll single-message receives until one arrives; fails naming <paramref name="what"/> otherwise.</summary>
    private static async Task<Message> TakeOne(AmazonSQSClient sqs, string url, string what, double budgetS = 30.0)
    {
        var deadline = FidelityTime.StartNew();
        while (true)
        {
            var got = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url,
                MaxNumberOfMessages = 1,
                WaitTimeSeconds = 2,
                MessageSystemAttributeNames = [.. SysAttrs],
            })).Messages ?? [];
            if (got.Count > 0)
            {
                return got[0];
            }

            if (deadline.Elapsed.TotalSeconds > budgetS)
            {
                throw Fail($"no message arrived within {budgetS}s while waiting for {what}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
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
