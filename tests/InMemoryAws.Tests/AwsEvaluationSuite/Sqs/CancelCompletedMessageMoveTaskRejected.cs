// Translated from behavioral/sqs/check_cancel_completed_message_move_task_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using System.Globalization;
using System.Text.Json;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.cancel-completed-message-move-task-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CancelCompletedMessageMoveTaskRejected
{
    private const string Check = "cancel-completed-message-move-task-rejected";
    private static readonly string[] Final = ["COMPLETED", "CANCELLED", "FAILED"];
    private const int Batch = 6;

    /// <summary>
    /// CancelMessageMoveTask refuses the handle of a task that already COMPLETED and leaves that task
    /// and its moved message as they were, while a RUNNING task's handle is cancelled.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/APIReference/API_CancelMessageMoveTask.html
    /// </summary>
    [Test]
    [DisplayName("sqs.cancel-completed-message-move-task-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var dlqUrl = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-mvcancel-dlq-"), Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(dlqUrl));
        var dlqArn = await QueueArn(sqs, dlqUrl);
        var srcUrl = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-mvcancel-src-"),
            Attributes = new()
            {
                ["RedrivePolicy"] = JsonSerializer.Serialize(new Dictionary<string, object> { ["deadLetterTargetArn"] = dlqArn, ["maxReceiveCount"] = 1 }),
            },
            Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(srcUrl));
        ctx.OnCleanup(() => Quiesce(sqs, dlqArn));

        await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = srcUrl, MessageBody = "moved-once" });
        await FillDlq(sqs, srcUrl, dlqUrl, 1);
        var doneHandle = (await sqs.StartMessageMoveTaskAsync(new StartMessageMoveTaskRequest { SourceArn = dlqArn })).TaskHandle;
        var done = await SettleNewest(sqs, dlqArn);
        Ensure(done.Status == "COMPLETED", $"the one-message move task ended '{done.Status}'");

        var got = await Refusal(() => sqs.CancelMessageMoveTaskAsync(new CancelMessageMoveTaskRequest { TaskHandle = doneHandle }));
        var expected = ("InvalidParameterValue", "Only active tasks can be cancelled.");
        Ensure(got == expected, $"cancelling a COMPLETED task answered {got}");

        // The refused cancel changed nothing: the task is still COMPLETED and the message stays moved.
        var after = (await sqs.ListMessageMoveTasksAsync(new ListMessageMoveTasksRequest { SourceArn = dlqArn })).Results ?? [];
        Ensure(after.Count == 1 && after[0].StartedTimestamp == done.StartedTimestamp && after[0].Status == "COMPLETED",
            $"after the refused cancel the newest task reads {string.Join(", ", after.Select(Describe))}");
        List<Message> gotBack = [];
        var deadline = FidelityTime.StartNew();
        while (gotBack.Count == 0 && deadline.Elapsed < TimeSpan.FromSeconds(60))
        {
            gotBack = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = srcUrl, MaxNumberOfMessages = 10, WaitTimeSeconds = 2 })).Messages ?? [];
        }

        Ensure(gotBack.Select(m => m.Body).SequenceEqual(["moved-once"]),
            $"the source queue returned [{string.Join(", ", gotBack.Select(m => $"'{m.Body}'"))}], expected the moved message; " +
            $"the DLQ shows {await Visible(sqs, dlqUrl)} visible");
        await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = srcUrl, ReceiptHandle = gotBack[0].ReceiptHandle });

        // Legal neighbour: a RUNNING task's handle is cancelled and the task settles CANCELLED.
        await sqs.SendMessageBatchAsync(new SendMessageBatchRequest
        {
            QueueUrl = srcUrl,
            Entries = Enumerable.Range(0, Batch).Select(i => new SendMessageBatchRequestEntry { Id = $"m{i}", MessageBody = $"slow-{i}" }).ToList(),
        });
        await FillDlq(sqs, srcUrl, dlqUrl, Batch);
        var runningHandle = (await sqs.StartMessageMoveTaskAsync(new StartMessageMoveTaskRequest
        {
            SourceArn = dlqArn, MaxNumberOfMessagesPerSecond = 1,
        })).TaskHandle;
        var cancelled = await sqs.CancelMessageMoveTaskAsync(new CancelMessageMoveTaskRequest { TaskHandle = runningHandle });
        var moved = cancelled.ApproximateNumberOfMessagesMoved;
        Ensure(moved is >= 0 and < Batch, $"the cancel reported {moved} of {Batch} messages already moved");
        var final = await SettleNewest(sqs, dlqArn);
        Ensure(final.Status == "CANCELLED", $"the cancelled task settled '{final.Status}'");
    }

    private static string Describe(ListMessageMoveTasksResultEntry t) =>
        $"{{Status={t.Status}, StartedTimestamp={t.StartedTimestamp}, TaskHandle={t.TaskHandle}}}";

    /// <summary>(code, message) of the error fn raises; a success raises AssertionError.</summary>
    private static async Task<(string?, string?)> Refusal<T>(Func<Task<T>> fn)
        where T : class
    {
        var (answer, error) = await FidelityContext.Capture(fn);
        if (error is not null)
        {
            return (error.Code, error.Message);
        }

        throw Fail($"the cancel was expected to be refused but succeeded: {answer}");
    }

    private static async Task<string> QueueArn(AmazonSQSClient sqs, string url) =>
        (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes["QueueArn"];

    private static async Task<int> Visible(AmazonSQSClient sqs, string url) =>
        int.Parse((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["ApproximateNumberOfMessages"] }))
            .Attributes["ApproximateNumberOfMessages"], CultureInfo.InvariantCulture);

    /// <summary>
    /// Receive the source past maxReceiveCount=1 until want distinct messages are received
    /// from the DLQ, then release them there so a move task finds every one.
    /// </summary>
    private static async Task FillDlq(AmazonSQSClient sqs, string srcUrl, string dlqUrl, int want, double budgetSeconds = 120.0)
    {
        var deadline = FidelityTime.StartNew();
        Dictionary<string, string> held = [];
        while (held.Count < want)
        {
            if (deadline.Elapsed > TimeSpan.FromSeconds(budgetSeconds))
            {
                throw Fail($"only {held.Count} of {want} messages reached the dead-letter queue");
            }

            await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = srcUrl, MaxNumberOfMessages = 10, WaitTimeSeconds = 1, VisibilityTimeout = 0 });
            foreach (var m in (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = dlqUrl, MaxNumberOfMessages = 10, WaitTimeSeconds = 1, VisibilityTimeout = 60,
            })).Messages ?? [])
            {
                held[m.MessageId] = m.ReceiptHandle;
            }
        }

        foreach (var handle in held.Values)
        {
            await sqs.ChangeMessageVisibilityAsync(new ChangeMessageVisibilityRequest { QueueUrl = dlqUrl, ReceiptHandle = handle, VisibilityTimeout = 0 });
        }
    }

    private static async Task<List<ListMessageMoveTasksResultEntry>> Listed(AmazonSQSClient sqs, string dlqArn) =>
        (await sqs.ListMessageMoveTasksAsync(new ListMessageMoveTasksRequest { SourceArn = dlqArn, MaxResults = 10 })).Results ?? [];

    /// <summary>The newest listed task once its status is terminal.</summary>
    private static async Task<ListMessageMoveTasksResultEntry> SettleNewest(AmazonSQSClient sqs, string dlqArn, double budgetSeconds = 240.0)
    {
        var deadline = FidelityTime.StartNew();
        while (true)
        {
            var tasks = (await sqs.ListMessageMoveTasksAsync(new ListMessageMoveTasksRequest { SourceArn = dlqArn })).Results ?? [];
            if (tasks.Count > 0 && Final.Contains(tasks[0].Status))
            {
                return tasks[0];
            }

            if (deadline.Elapsed > TimeSpan.FromSeconds(budgetSeconds))
            {
                throw Fail($"the move task never reached a terminal status: [{string.Join(", ", tasks.Select(Describe))}]");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>Cancel a move task still running on the DLQ and wait until none is active.</summary>
    private static async Task Quiesce(AmazonSQSClient sqs, string dlqArn, double budgetSeconds = 90.0)
    {
        foreach (var t in await Listed(sqs, dlqArn))
        {
            if (t.Status == "RUNNING" && !string.IsNullOrEmpty(t.TaskHandle))
            {
                await sqs.CancelMessageMoveTaskAsync(new CancelMessageMoveTaskRequest { TaskHandle = t.TaskHandle });
            }
        }

        var deadline = FidelityTime.StartNew();
        while ((await Listed(sqs, dlqArn)).Any(t => t.Status is "RUNNING" or "CANCELLING"))
        {
            if (deadline.Elapsed > TimeSpan.FromSeconds(budgetSeconds))
            {
                throw Fail("a move task on the dead-letter queue stayed active");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
