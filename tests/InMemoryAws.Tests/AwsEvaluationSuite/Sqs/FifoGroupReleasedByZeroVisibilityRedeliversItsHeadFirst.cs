// Translated from behavioral/sqs/check_fifo_group_released_by_zero_visibility_redelivers_its_head_first.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.fifo-group-released-by-zero-visibility-redelivers-its-head-first</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoGroupReleasedByZeroVisibilityRedeliversItsHeadFirst
{
    private const string Check = "fifo-group-released-by-zero-visibility-redelivers-its-head-first";
    private static readonly string[] GoneQueue = ["AWS.SimpleQueueService.NonExistentQueue", "QueueDoesNotExist"];

    // Long enough that no natural expiry can release the held group while the check runs.
    private const int HoldS = 600;

    /// <summary>
    /// A FIFO group stays held while its head is in flight, and resetting the head's visibility to 0
    /// releases it: the same head comes back first, and the next message only after it is deleted.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/SQSDeveloperGuide/FIFO-queues-understanding-logic.html
    /// </summary>
    [Test]
    [DisplayName("sqs.fifo-group-released-by-zero-visibility-redelivers-its-head-first")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-fifohead-") + ".fifo";
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = name,
            Attributes = new() { ["FifoQueue"] = "true", ["VisibilityTimeout"] = HoldS.ToString(System.Globalization.CultureInfo.InvariantCulture) },
            Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(url), GoneQueue));

        const string held = "held-group", other = "control-group";
        var sent = new Dictionary<string, string>();
        foreach (var (body, group) in new[] { ("held-1", held), ("held-2", held), ("control-1", other) })
        {
            var resp = await sqs.SendMessageAsync(new SendMessageRequest
            {
                QueueUrl = url, MessageBody = body, MessageGroupId = group, MessageDeduplicationId = body,
            });
            sent[body] = resp.MessageId;
        }

        // Order holds only within a group, so the two groups' heads may arrive in either order; the
        // held group's second message must not arrive while its head is in flight.
        var heads = new Dictionary<string, Message>();
        var deadline = FidelityTime.StartNew();
        while (heads.Count < 2)
        {
            if (deadline.Elapsed.TotalSeconds > 30)
            {
                throw Fail($"only [{string.Join(", ", heads.Keys.Order(StringComparer.Ordinal))}] were delivered within 30s");
            }

            foreach (var msg in await ReceiveOne(sqs, url, 2))
            {
                Ensure(msg.Body != "held-2",
                    "the held group delivered its second message before its head was deleted");
                Ensure(!heads.ContainsKey(msg.Body), $"'{msg.Body}' was delivered again while in flight");
                Ensure(msg.MessageId == sent[msg.Body],
                    $"the delivered '{msg.Body}' carries a MessageId other than its send's");
                heads[msg.Body] = msg;
            }
        }

        var (head, control) = (heads["held-1"], heads["control-1"]);

        // The other group delivered while the head was in flight: the queue is not stalled.
        await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = control.ReceiptHandle });

        var blocked = await ReceiveOne(sqs, url, 5);
        Ensure(blocked.Count == 0,
            $"the held group delivered [{string.Join(", ", blocked.Select(m => m.Body))}] while its head was in flight");

        await sqs.ChangeMessageVisibilityAsync(new ChangeMessageVisibilityRequest
        {
            QueueUrl = url, ReceiptHandle = head.ReceiptHandle, VisibilityTimeout = 0,
        });
        var again = await PollOne(sqs, url, 30);
        Ensure(again.Body == "held-1" && again.MessageId == sent["held-1"],
            $"after the visibility reset the group delivered '{again.Body}', expected its head again");
        var count = again.Attributes["ApproximateReceiveCount"];
        Ensure(count == "2", $"the redelivered head reports ApproximateReceiveCount '{count}', expected '2'");
        Ensure(again.Attributes["MessageGroupId"] == held,
            $"the redelivered head names group '{again.Attributes["MessageGroupId"]}'");

        var still = await ReceiveOne(sqs, url, 5);
        Ensure(still.Count == 0,
            $"the redelivered head did not re-hold its group: [{string.Join(", ", still.Select(m => m.Body))}] arrived");

        await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = again.ReceiptHandle });
        var nxt = await PollOne(sqs, url, 30);
        Ensure(nxt.Body == "held-2" && nxt.MessageId == sent["held-2"],
            $"after the head was deleted the group delivered '{nxt.Body}', expected its second message");
        await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = nxt.ReceiptHandle });
    }

    private static async Task<List<Message>> ReceiveOne(AmazonSQSClient sqs, string url, int waitS) =>
        (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
        {
            QueueUrl = url, MaxNumberOfMessages = 1, WaitTimeSeconds = waitS,
            MessageSystemAttributeNames = ["MessageGroupId", "ApproximateReceiveCount"],
        })).Messages ?? [];

    /// <summary>The next message delivered within <paramref name="budgetS"/>; fails when none arrives.</summary>
    private static async Task<Message> PollOne(AmazonSQSClient sqs, string url, double budgetS)
    {
        var deadline = FidelityTime.StartNew();
        while (true)
        {
            var got = await ReceiveOne(sqs, url, 2);
            if (got.Count > 0)
            {
                return got[0];
            }

            if (deadline.Elapsed.TotalSeconds > budgetS)
            {
                throw Fail($"no message was delivered within {budgetS}s");
            }
        }
    }

    /// <summary>A cleanup running <paramref name="undo"/>; only the queue's own not-found codes mean it is gone.</summary>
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
