// Translated from behavioral/sqs/check_list_message_move_tasks_defaults_to_the_most_recent_task.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using System.Globalization;
using System.Text.Json;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.list-message-move-tasks-defaults-to-the-most-recent-task</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListMessageMoveTasksDefaultsToTheMostRecentTask
{
    private const string Check = "list-message-move-tasks-defaults-to-the-most-recent-task";
    private static readonly HashSet<string> Terminal = ["COMPLETED", "CANCELLED", "FAILED"];

    /// <summary>
    /// ListMessageMoveTasks without MaxResults lists only the most recent of two completed tasks on
    /// a dead-letter queue, MaxResults=10 lists both as COMPLETED between the same queues, and every
    /// message is either on the destination or still on the dead-letter queue, exactly once.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/APIReference/API_ListMessageMoveTasks.html
    /// </summary>
    [Test]
    [DisplayName("sqs.list-message-move-tasks-defaults-to-the-most-recent-task")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var (dlqUrl, dlqArn) = await Queue(ctx, sqs, "dlq");
        await Queue(ctx, sqs, "src", new()
        {
            ["RedrivePolicy"] = JsonSerializer.Serialize(new Dictionary<string, object> { ["deadLetterTargetArn"] = dlqArn, ["maxReceiveCount"] = "3" }),
        });
        var (destUrl, destArn) = await Queue(ctx, sqs, "dest");
        var budget = Math.Min(240.0, Math.Max(30.0, ctx.TimeLeftSeconds / 3));

        string[] firstBatch = ["wave1-a", "wave1-b"];
        foreach (var body in firstBatch)
        {
            await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = dlqUrl, MessageBody = body });
        }

        await AwaitVisible(sqs, dlqUrl, firstBatch.Length, budget);
        await RunTask(sqs, dlqArn, destArn, 1, budget);

        string[] secondBatch = ["wave2-a", "wave2-b", "wave2-c"];
        foreach (var body in secondBatch)
        {
            await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = dlqUrl, MessageBody = body });
        }

        await AwaitVisible(sqs, dlqUrl, secondBatch.Length, budget);
        await RunTask(sqs, dlqArn, destArn, 2, budget);

        var moved = await DrainBodies(sqs, destUrl);
        var left = await DrainBodies(sqs, dlqUrl);
        Ensure(moved.Count > 0, "no message reached the destination queue");
        Ensure(moved.Concat(left).Order(StringComparer.Ordinal).SequenceEqual(firstBatch.Concat(secondBatch).Order(StringComparer.Ordinal)),
            $"messages were not conserved: destination {Show(moved)}, dead-letter queue {Show(left)}");

        var @default = (await sqs.ListMessageMoveTasksAsync(new ListMessageMoveTasksRequest { SourceArn = dlqArn })).Results ?? [];
        Ensure(@default.Count == 1, $"default listing returned {@default.Count} tasks, expected 1");
        var both = (await sqs.ListMessageMoveTasksAsync(new ListMessageMoveTasksRequest { SourceArn = dlqArn, MaxResults = 10 })).Results ?? [];
        Ensure(both.Count == 2, $"MaxResults=10 listed {both.Count} tasks, expected the 2 started");
        var sorted = both.OrderBy(t => t.StartedTimestamp).ToList();
        var (oldest, newest) = (sorted[0], sorted[1]);
        Ensure(@default[0].StartedTimestamp == newest.StartedTimestamp,
            "the default listing is not the most recently started task: started " +
            $"{@default[0].StartedTimestamp - oldest.StartedTimestamp} ms after the first task, " +
            $"the newest {newest.StartedTimestamp - oldest.StartedTimestamp} ms after");
        foreach (var t in both)
        {
            Ensure(t.Status == "COMPLETED" && t.SourceArn == dlqArn && t.DestinationArn == destArn,
                $"task status '{t.Status}', source matches {(t.SourceArn == dlqArn ? "True" : "False")}, " +
                $"destination matches {(t.DestinationArn == destArn ? "True" : "False")}");
            Ensure(t.TaskHandle is null, "a completed task still lists a TaskHandle");
        }
    }

    private static string Show(IEnumerable<string> bodies) =>
        "[" + string.Join(", ", bodies.Order(StringComparer.Ordinal).Select(b => $"'{b}'")) + "]";

    private static async Task<(string Url, string Arn)> Queue(FidelityContext ctx, AmazonSQSClient sqs, string label, Dictionary<string, string>? attributes = null)
    {
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName($"sim2real-mmt-{label}-"),
            Attributes = attributes ?? [],
            Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));
        var arn = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes["QueueArn"];
        return (url, arn);
    }

    /// <summary>Poll until the queue's approximate visible count reads count, which a task sizes from.</summary>
    private static async Task AwaitVisible(AmazonSQSClient sqs, string url, int count, double budgetSeconds)
    {
        var deadline = FidelityTime.StartNew();
        while (true)
        {
            var attrs = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["ApproximateNumberOfMessages"] })).Attributes;
            if (int.Parse(attrs["ApproximateNumberOfMessages"], CultureInfo.InvariantCulture) == count)
            {
                return;
            }

            if (deadline.Elapsed > TimeSpan.FromSeconds(budgetSeconds))
            {
                throw Fail($"queue never showed {count} visible messages: ApproximateNumberOfMessages={attrs["ApproximateNumberOfMessages"]}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>Start the nth move task and poll until it is listed, terminal and COMPLETED.</summary>
    private static async Task RunTask(AmazonSQSClient sqs, string dlqArn, string destArn, int nth, double budgetSeconds)
    {
        var handle = (await sqs.StartMessageMoveTaskAsync(new StartMessageMoveTaskRequest { SourceArn = dlqArn, DestinationArn = destArn })).TaskHandle;
        var deadline = FidelityTime.StartNew();
        ListMessageMoveTasksResultEntry? latest;
        while (true)
        {
            var tasks = (await sqs.ListMessageMoveTasksAsync(new ListMessageMoveTasksRequest { SourceArn = dlqArn, MaxResults = 10 })).Results ?? [];
            var mine = tasks.Where(t => t.TaskHandle == handle).ToList();
            latest = tasks.MaxBy(t => t.StartedTimestamp);
            if (tasks.Count >= nth && mine.Count == 0 && latest?.Status is { } s && Terminal.Contains(s))
            {
                break;
            }

            if (deadline.Elapsed > TimeSpan.FromSeconds(budgetSeconds))
            {
                throw Fail($"move task {nth} not terminal within {budgetSeconds}s: " +
                    $"[{string.Join(", ", tasks.Select(t => $"{{Status={t.Status}, TaskHandle={t.TaskHandle}}}"))}]");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        Ensure(latest.Status == "COMPLETED", $"move task ended '{latest.Status}': FailureReason={latest.FailureReason}");
    }

    /// <summary>Bodies received and deleted until three consecutive long polls come back empty.</summary>
    private static async Task<List<string>> DrainBodies(AmazonSQSClient sqs, string url, double budgetSeconds = 60.0)
    {
        Dictionary<string, string> bodies = [];
        var idle = 0;
        var deadline = FidelityTime.StartNew();
        while (idle < 3 && deadline.Elapsed < TimeSpan.FromSeconds(budgetSeconds))
        {
            var msgs = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2 })).Messages ?? [];
            idle = msgs.Count > 0 ? 0 : idle + 1;
            foreach (var m in msgs)
            {
                bodies[m.MessageId] = m.Body;
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
            }
        }

        return [.. bodies.Values];
    }
}
