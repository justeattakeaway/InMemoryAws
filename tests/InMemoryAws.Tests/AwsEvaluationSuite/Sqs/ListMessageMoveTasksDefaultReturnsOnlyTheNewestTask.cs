// Translated from behavioral/sqs/check_list_message_move_tasks_default_returns_only_the_newest_task.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using System.Text.Json;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.list-message-move-tasks-default-returns-only-the-newest-task</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListMessageMoveTasksDefaultReturnsOnlyTheNewestTask
{
    private const string Check = "list-message-move-tasks-default-returns-only-the-newest-task";
    private static readonly HashSet<string> SettledStatuses = ["COMPLETED", "CANCELLED", "FAILED"];

    /// <summary>
    /// ListMessageMoveTasks without MaxResults lists only the most recent task of a DLQ, with its
    /// explicit destination and rate; MaxResults=10 lists both, the older without either field.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/APIReference/API_ListMessageMoveTasks.html
    /// </summary>
    [Test]
    [DisplayName("sqs.list-message-move-tasks-default-returns-only-the-newest-task")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var dlqUrl = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-mvlist-dlq-"), Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(dlqUrl));
        var dlqArn = await Arn(sqs, dlqUrl);
        var redrive = JsonSerializer.Serialize(new Dictionary<string, object> { ["deadLetterTargetArn"] = dlqArn, ["maxReceiveCount"] = 1 });
        var srcUrl = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-mvlist-src-"),
            Attributes = new() { ["RedrivePolicy"] = redrive },
            Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(srcUrl));
        var srcArn = await Arn(sqs, srcUrl);
        ctx.OnCleanup(() => StopRunning(sqs, dlqArn));

        // First task: no destination and no rate given, so both stay unset on its entry.
        await DeadLetterOne(sqs, srcUrl, dlqUrl, "first-redrive");
        await sqs.StartMessageMoveTaskAsync(new StartMessageMoveTaskRequest { SourceArn = dlqArn });
        var first = await UntilSettled(sqs, dlqArn, (await NewestOtherThan(sqs, dlqArn, [])).StartedTimestamp);
        Ensure(first.Status == "COMPLETED", $"first move task ended '{first.Status}'");
        await Take(sqs, srcUrl, "first-redrive");

        // Second task: explicit destination and rate.
        await DeadLetterOne(sqs, srcUrl, dlqUrl, "second-redrive");
        await sqs.StartMessageMoveTaskAsync(new StartMessageMoveTaskRequest { SourceArn = dlqArn, DestinationArn = srcArn, MaxNumberOfMessagesPerSecond = 5 });
        HashSet<long?> seen = [first.StartedTimestamp];
        var second = await UntilSettled(sqs, dlqArn, (await NewestOtherThan(sqs, dlqArn, seen)).StartedTimestamp);
        Ensure(second.Status == "COMPLETED", $"second move task ended '{second.Status}'");
        Ensure(second.StartedTimestamp > first.StartedTimestamp,
            $"second task started at {second.StartedTimestamp}, not after {first.StartedTimestamp}");

        var @default = await Tasks(sqs, dlqArn);
        Ensure(@default.Select(t => t.StartedTimestamp).SequenceEqual([second.StartedTimestamp]),
            $"the default listing gave started times [{string.Join(", ", @default.Select(t => t.StartedTimestamp))}], " +
            $"expected only the newest {second.StartedTimestamp}");
        var newest = @default[0];
        Ensure(newest.DestinationArn == srcArn, "the newest task's DestinationArn is not the source");
        Ensure(newest.MaxNumberOfMessagesPerSecond == 5,
            $"the newest task's rate was {newest.MaxNumberOfMessagesPerSecond?.ToString() ?? "None"}, expected 5");
        Ensure(newest.TaskHandle is null, "a COMPLETED task's listing entry still carries a TaskHandle");

        var both = (await Tasks(sqs, dlqArn, 10)).ToDictionary(t => t.StartedTimestamp ?? -1);
        Ensure(both.Keys.ToHashSet().SetEquals([first.StartedTimestamp ?? -1, second.StartedTimestamp ?? -1]),
            $"MaxResults=10 listed {both.Count} tasks with started times [{string.Join(", ", both.Keys.Order())}]");
        var older = both[first.StartedTimestamp ?? -1];
        Ensure(older.DestinationArn is null && older.MaxNumberOfMessagesPerSecond is null,
            $"the task started with neither destination nor rate lists DestinationArn={older.DestinationArn}, " +
            $"MaxNumberOfMessagesPerSecond={older.MaxNumberOfMessagesPerSecond}");

        // The second redriven message is back on the source queue too.
        await Take(sqs, srcUrl, "second-redrive");
    }

    private static string Describe(ListMessageMoveTasksResultEntry t) =>
        $"{{Status={t.Status}, StartedTimestamp={t.StartedTimestamp}, TaskHandle={t.TaskHandle}}}";

    private static async Task<string> Arn(AmazonSQSClient sqs, string url) =>
        (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes["QueueArn"];

    /// <summary>
    /// Send body to the source, receive it past maxReceiveCount=1 until the DLQ yields it,
    /// then release it there so a move task finds it.
    /// </summary>
    private static async Task DeadLetterOne(AmazonSQSClient sqs, string srcUrl, string dlqUrl, string body, double budgetSeconds = 90.0)
    {
        await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = srcUrl, MessageBody = body });
        var deadline = FidelityTime.StartNew();
        while (true)
        {
            await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = srcUrl, WaitTimeSeconds = 1, VisibilityTimeout = 0 });
            var got = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = dlqUrl, WaitTimeSeconds = 1 })).Messages ?? [];
            if (got.Count > 0)
            {
                Ensure(got[0].Body == body, $"the DLQ held '{got[0].Body}', expected '{body}'");
                await sqs.ChangeMessageVisibilityAsync(new ChangeMessageVisibilityRequest
                {
                    QueueUrl = dlqUrl, ReceiptHandle = got[0].ReceiptHandle, VisibilityTimeout = 0,
                });
                return;
            }

            if (deadline.Elapsed > TimeSpan.FromSeconds(budgetSeconds))
            {
                throw Fail($"message '{body}' never reached the dead-letter queue");
            }
        }
    }

    private static async Task<List<ListMessageMoveTasksResultEntry>> Tasks(AmazonSQSClient sqs, string dlqArn, int? maxResults = null)
    {
        var request = new ListMessageMoveTasksRequest { SourceArn = dlqArn };
        if (maxResults is not null)
        {
            request.MaxResults = maxResults;
        }

        return (await sqs.ListMessageMoveTasksAsync(request)).Results ?? [];
    }

    /// <summary>The task started at started once it reaches a terminal status.</summary>
    private static async Task<ListMessageMoveTasksResultEntry> UntilSettled(AmazonSQSClient sqs, string dlqArn, long? started, double budgetSeconds = 240.0)
    {
        var deadline = FidelityTime.StartNew();
        while (true)
        {
            var mine = (await Tasks(sqs, dlqArn, 10)).Where(t => t.StartedTimestamp == started).ToList();
            if (mine.Count > 0 && SettledStatuses.Contains(mine[0].Status))
            {
                return mine[0];
            }

            if (deadline.Elapsed > TimeSpan.FromSeconds(budgetSeconds))
            {
                throw Fail($"move task never settled; last listing entry [{string.Join(", ", mine.Select(Describe))}]");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>The default listing's entry once it names a task not in seen (started times).</summary>
    private static async Task<ListMessageMoveTasksResultEntry> NewestOtherThan(AmazonSQSClient sqs, string dlqArn, HashSet<long?> seen, double budgetSeconds = 60.0)
    {
        var deadline = FidelityTime.StartNew();
        while (true)
        {
            var listed = await Tasks(sqs, dlqArn);
            if (listed.Count > 0 && !seen.Contains(listed[0].StartedTimestamp))
            {
                Ensure(listed.Count == 1, $"the default listing held {listed.Count} entries");
                return listed[0];
            }

            if (deadline.Elapsed > TimeSpan.FromSeconds(budgetSeconds))
            {
                throw Fail($"the started task never became the listed newest: [{string.Join(", ", listed.Select(Describe))}]");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>Receive and delete body from url; raise if it never shows up.</summary>
    private static async Task Take(AmazonSQSClient sqs, string url, string body, double budgetSeconds = 60.0)
    {
        var deadline = FidelityTime.StartNew();
        while (deadline.Elapsed < TimeSpan.FromSeconds(budgetSeconds))
        {
            foreach (var m in (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2 })).Messages ?? [])
            {
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
                if (m.Body == body)
                {
                    return;
                }

                throw Fail($"the source queue returned '{m.Body}' while '{body}' was due");
            }
        }

        throw Fail($"'{body}' never returned to the source queue");
    }

    /// <summary>Cancel any still-running move task on the DLQ and wait until none is active.</summary>
    private static async Task StopRunning(AmazonSQSClient sqs, string dlqArn, double budgetSeconds = 60.0)
    {
        var deadline = FidelityTime.StartNew();
        foreach (var t in await Tasks(sqs, dlqArn, 10))
        {
            if (t.Status == "RUNNING" && !string.IsNullOrEmpty(t.TaskHandle))
            {
                await sqs.CancelMessageMoveTaskAsync(new CancelMessageMoveTaskRequest { TaskHandle = t.TaskHandle });
            }
        }

        while ((await Tasks(sqs, dlqArn, 10)).Any(t => t.Status is "RUNNING" or "CANCELLING"))
        {
            if (deadline.Elapsed > TimeSpan.FromSeconds(budgetSeconds))
            {
                throw Fail("a move task on the dead-letter queue is still active");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
