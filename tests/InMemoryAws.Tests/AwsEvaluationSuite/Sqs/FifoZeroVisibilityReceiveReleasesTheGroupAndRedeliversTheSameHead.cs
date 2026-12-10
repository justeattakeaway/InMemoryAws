// Translated from behavioral/sqs/check_fifo_zero_visibility_receive_releases_the_group_and_redelivers_the_same_head.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.fifo-zero-visibility-receive-releases-the-group-and-redelivers-the-same-head</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoZeroVisibilityReceiveReleasesTheGroupAndRedeliversTheSameHead
{
    private const string Check = "fifo-zero-visibility-receive-releases-the-group-and-redelivers-the-same-head";

    /// <summary>
    /// In a FIFO group, a receive with VisibilityTimeout=0 frees the group at once and the next
    /// receive returns that same head again, never the message behind it, which waits for the delete.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/SQSDeveloperGuide/sqs-visibility-timeout.html
    /// </summary>
    [Test]
    [DisplayName("sqs.fifo-zero-visibility-receive-releases-the-group-and-redelivers-the-same-head")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var nonce = Guid.NewGuid().ToString("N")[..10];
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-sqs-fifoviszero-") + ".fifo",
            Attributes = new() { ["FifoQueue"] = "true", ["VisibilityTimeout"] = "600" },
            Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(GoneOk(() => sqs.DeleteQueueAsync(url), "AWS.SimpleQueueService.NonExistentQueue"));

        var (head, behind) = ($"head-{nonce}", $"behind-{nonce}");
        string[] bodies = [head, behind];
        for (var i = 0; i < bodies.Length; i++)
        {
            await sqs.SendMessageAsync(new SendMessageRequest
            {
                QueueUrl = url, MessageBody = bodies[i], MessageGroupId = "lane", MessageDeduplicationId = $"{nonce}-{i}",
            });
        }

        var first = await Next(sqs, url, 60.0, visibilityTimeout: 0);
        Ensure((first.Body, first.Attributes["ApproximateReceiveCount"]) == (head, "1"),
            "the first receive should return the group head once received; got " +
            $"'{first.Body}' count '{first.Attributes["ApproximateReceiveCount"]}'");

        var again = await Next(sqs, url, 60.0);
        Ensure((again.Body, again.Attributes["ApproximateReceiveCount"]) == (head, "2"),
            "after a zero-timeout receive the group must hand out the same head again, not the next " +
            $"message; got '{again.Body}' count '{again.Attributes["ApproximateReceiveCount"]}'");

        // Control: now the head is in flight under the queue's 600 s timeout, so the group is held.
        var blocked = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 3 })).Messages ?? [];
        Ensure(blocked.Count == 0,
            "the group should be held while its head is in flight, yet the receive returned " +
            $"[{string.Join(", ", blocked.Select(m => m.Body))}]");

        await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = again.ReceiptHandle });
        var after = await Next(sqs, url, 60.0);
        Ensure((after.Body, after.Attributes["ApproximateReceiveCount"]) == (behind, "1"),
            "deleting the head should release the next message, received once; got " +
            $"'{after.Body}' count '{after.Attributes["ApproximateReceiveCount"]}'");
        await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = after.ReceiptHandle });

        // Independent read: both deletes took effect.
        var deadline = FidelityTime.StartNew();
        string[] names = ["ApproximateNumberOfMessages", "ApproximateNumberOfMessagesNotVisible"];
        (string, string) counts;
        while (true)
        {
            var a = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = [.. names] })).Attributes;
            counts = (a[names[0]], a[names[1]]);
            if (counts == ("0", "0") || deadline.Elapsed.TotalSeconds > 60)
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        Ensure(counts == ("0", "0"), $"(visible, in-flight) after both deletes was {counts}");
    }

    /// <summary>Long-poll for one message of the queue; fail when none arrives within the budget.</summary>
    private static async Task<Message> Next(AmazonSQSClient sqs, string url, double budgetS, int? visibilityTimeout = null)
    {
        var deadline = FidelityTime.StartNew();
        while (true)
        {
            var got = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 1, WaitTimeSeconds = 2,
                MessageSystemAttributeNames = ["ApproximateReceiveCount"], VisibilityTimeout = visibilityTimeout,
            })).Messages ?? [];
            if (got.Count > 0)
            {
                return got[0];
            }

            if (deadline.Elapsed.TotalSeconds > budgetS)
            {
                throw Fail($"no message was received within {budgetS:F0}s");
            }
        }
    }

    /// <summary>Wrap a delete so that only the queue's own not-found codes are swallowed.</summary>
    private static Func<Task> GoneOk(Func<Task> undo, params string[] notFound)
        => async () =>
        {
            var error = await FidelityContext.CaptureError(undo);
            if (error is not null && !notFound.Contains(error.Code))
            {
                throw error.Exception;
            }
        };
}
