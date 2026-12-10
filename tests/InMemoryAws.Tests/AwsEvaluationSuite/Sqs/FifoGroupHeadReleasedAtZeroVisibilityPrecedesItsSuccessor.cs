// Translated from behavioral/sqs/check_fifo_group_head_released_at_zero_visibility_precedes_its_successor.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.fifo-group-head-released-at-zero-visibility-precedes-its-successor</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoGroupHeadReleasedAtZeroVisibilityPrecedesItsSuccessor
{
    private const int HoldS = 120;
    private static readonly List<string> SysAttrs = ["ApproximateReceiveCount", "MessageGroupId"];

    /// <summary>
    /// While a FIFO group's head is in flight its successor is withheld but another group is served;
    /// a zero visibility timeout hands back the same head, and only its delete releases the successor.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/SQSDeveloperGuide/FIFO-queues-understanding-logic.html
    /// </summary>
    [Test]
    [DisplayName("sqs.fifo-group-head-released-at-zero-visibility-precedes-its-successor")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("fifo-head-") + ".fifo";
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

        const string locked = "orders", other = "audit";
        const string headBody = "orders-step-1", nextBody = "orders-step-2", otherBody = "audit-step-1";
        foreach (var body in new[] { headBody, nextBody })
        {
            await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = body, MessageGroupId = locked });
        }

        var first = await ReceiveUntil(sqs, url, 1, "the head of the only group");
        Ensure(first.Select(m => m.Body).SequenceEqual([headBody]),
            $"the first receive should hand out '{headBody}', got [{string.Join(", ", first.Select(m => m.Body))}]");
        var head = first[0];

        await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = otherBody, MessageGroupId = other });
        var served = await ReceiveUntil(sqs, url, 10, "the message of the second group");
        Ensure(served.Select(m => m.Body).SequenceEqual([otherBody]),
            $"with '{headBody}' in flight only '{otherBody}' may be served, " +
            $"got [{string.Join(", ", served.Select(m => m.Body))}]");
        Ensure(served[0].Attributes["MessageGroupId"] == other,
            $"served message names group '{served[0].Attributes.GetValueOrDefault("MessageGroupId")}', not '{other}'");
        await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = served[0].ReceiptHandle });

        await sqs.ChangeMessageVisibilityAsync(new ChangeMessageVisibilityRequest
        {
            QueueUrl = url, ReceiptHandle = head.ReceiptHandle, VisibilityTimeout = 0,
        });
        var again = await ReceiveUntil(sqs, url, 1, "the released head");
        Ensure(again[0].MessageId == head.MessageId, $"releasing the head should return it, not '{again[0].Body}'");
        Ensure(again[0].Attributes["ApproximateReceiveCount"] == "2",
            "the re-received head should count 2 receives, got " +
            $"'{again[0].Attributes.GetValueOrDefault("ApproximateReceiveCount")}'");

        await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = again[0].ReceiptHandle });
        var successor = await ReceiveUntil(sqs, url, 10, "the successor after the head's delete");
        Ensure(successor.Select(m => m.Body).SequenceEqual([nextBody]),
            $"after deleting the head only '{nextBody}' should remain, " +
            $"got [{string.Join(", ", successor.Select(m => m.Body))}]");
        Ensure(successor[0].Attributes["ApproximateReceiveCount"] == "1",
            "the successor was never handed out before, yet counts " +
            $"'{successor[0].Attributes.GetValueOrDefault("ApproximateReceiveCount")}' receives");
        Ensure(successor[0].Attributes["MessageGroupId"] == locked,
            $"successor names group '{successor[0].Attributes.GetValueOrDefault("MessageGroupId")}', not '{locked}'");
        await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = successor[0].ReceiptHandle });

        var deadline = FidelityTime.StartNew();
        while (true)
        {
            var attrs = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest
            {
                QueueUrl = url,
                AttributeNames = ["ApproximateNumberOfMessages", "ApproximateNumberOfMessagesNotVisible"],
            })).Attributes;
            var counts = (attrs["ApproximateNumberOfMessages"], attrs["ApproximateNumberOfMessagesNotVisible"]);
            if (counts == ("0", "0"))
            {
                break;
            }

            if (deadline.Elapsed.TotalSeconds > 60)
            {
                throw Fail($"queue should drain to (0 visible, 0 in flight), still {counts}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>Long-poll receives until one returns messages; fails naming <paramref name="what"/> when none arrive.</summary>
    private static async Task<List<Message>> ReceiveUntil(AmazonSQSClient sqs, string url, int limit, string what, double budgetS = 30.0)
    {
        var deadline = FidelityTime.StartNew();
        while (true)
        {
            var got = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url,
                MaxNumberOfMessages = limit,
                WaitTimeSeconds = 2,
                MessageSystemAttributeNames = [.. SysAttrs],
            })).Messages ?? [];
            if (got.Count > 0)
            {
                return got;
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
