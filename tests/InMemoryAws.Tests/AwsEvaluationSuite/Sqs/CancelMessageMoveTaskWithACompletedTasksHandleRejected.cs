// Translated from behavioral/sqs/check_cancel_message_move_task_with_a_completed_tasks_handle_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using System.Globalization;
using System.Text.Json;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.cancel-message-move-task-with-a-completed-tasks-handle-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CancelMessageMoveTaskWithACompletedTasksHandleRejected
{
    private static readonly string[] Early = [.. Enumerable.Range(0, 2).Select(i => $"finished-move-{i}")];
    private static readonly string[] Late = [.. Enumerable.Range(0, 20).Select(i => $"slow-move-{i}")];
    private static readonly HashSet<string> Settled = ["COMPLETED", "CANCELLED", "FAILED"];

    /// <summary>
    /// A redrive task that has COMPLETED can no longer be cancelled: its handle is refused while a
    /// later RUNNING task on the same dead-letter queue keeps running, and that task's own handle
    /// still cancels it. Cancelling stops the move without returning moved messages.
    /// </summary>
    [Test]
    [DisplayName("sqs.cancel-message-move-task-with-a-completed-tasks-handle-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var (dlqUrl, dlqArn) = await Queue(ctx, sqs, "-dlq");
        var (homeUrl, homeArn) = await Queue(ctx, sqs, "-home");
        await sqs.SetQueueAttributesAsync(homeUrl, new Dictionary<string, string>
        {
            ["RedrivePolicy"] = JsonSerializer.Serialize(new Dictionary<string, object> { ["deadLetterTargetArn"] = dlqArn, ["maxReceiveCount"] = 3 }),
        });

        async Task<ListMessageMoveTasksResultEntry?> Newest()
        {
            var found = (await sqs.ListMessageMoveTasksAsync(new ListMessageMoveTasksRequest { SourceArn = dlqArn })).Results ?? [];
            return found.Count > 0 ? found[0] : null;
        }

        await Fill(sqs, dlqUrl, Early);
        await Wait(() => Depth(sqs, dlqUrl), d => d == Early.Length, "seeding the first messages", 60, d => d.ToString(CultureInfo.InvariantCulture));
        var finished = (await sqs.StartMessageMoveTaskAsync(new StartMessageMoveTaskRequest { SourceArn = dlqArn, DestinationArn = homeArn })).TaskHandle;
        var first = await Wait(Newest, t => t?.Status is { } s && Settled.Contains(s), "the first move settling", 120, Describe);
        Ensure(first?.Status == "COMPLETED", $"the first move did not complete: {Describe(first)}");

        await Fill(sqs, dlqUrl, Late);
        await Wait(() => Depth(sqs, dlqUrl), d => d >= Late.Length, "seeding the later messages", 60, d => d.ToString(CultureInfo.InvariantCulture));
        // One message per second keeps the second move RUNNING long enough to act on it.
        var running = (await sqs.StartMessageMoveTaskAsync(new StartMessageMoveTaskRequest
        {
            SourceArn = dlqArn, DestinationArn = homeArn, MaxNumberOfMessagesPerSecond = 1,
        })).TaskHandle;
        ctx.OnCleanup(() => Stop(sqs, dlqArn, running));
        var live = await Wait(Newest, t => t?.MaxNumberOfMessagesPerSecond == 1
                && (t.Status == "RUNNING" || Settled.Contains(t.Status)),
            "the second move listing", 60, Describe);
        Ensure(live?.Status == "RUNNING" && live.TaskHandle == running,
            $"the second move must list as RUNNING under its own handle: {Describe(live)}");

        var got = await Refusal(() => sqs.CancelMessageMoveTaskAsync(new CancelMessageMoveTaskRequest { TaskHandle = finished }));
        var want = ("InvalidParameterValue", "Only active tasks can be cancelled.");
        Ensure(got == want, $"cancelling the completed move: expected {want}, got {got}");

        var after = await Newest();
        Ensure(after?.Status == "RUNNING" && after.TaskHandle == running,
            $"the refused cancel must leave the later move RUNNING under its handle: {Describe(after)}");

        await sqs.CancelMessageMoveTaskAsync(new CancelMessageMoveTaskRequest { TaskHandle = running });
        var both = await Wait(
            async () => (await sqs.ListMessageMoveTasksAsync(new ListMessageMoveTasksRequest { SourceArn = dlqArn, MaxResults = 10 })).Results ?? [],
            r => r.Count > 0 && Settled.Contains(r[0].Status), "the cancel settling", 120,
            r => "[" + string.Join(", ", r.Select(Describe)) + "]");
        var states = both.Select(t => t.Status).ToList();
        Ensure(states.SequenceEqual(["CANCELLED", "COMPLETED"]),
            $"newest first, the moves must read CANCELLED then COMPLETED, got [{string.Join(", ", states.Select(s => $"'{s}'"))}]");

        var home = await Bodies(sqs, homeUrl, 90, Early.Length + Late.Length);
        var left = await Bodies(sqs, dlqUrl, 90, Early.Length + Late.Length - home.Count);
        Ensure(home.Concat(left).Order(StringComparer.Ordinal).SequenceEqual(Early.Concat(Late).Order(StringComparer.Ordinal)),
            $"every message must sit in exactly one queue after the cancel: home {Show(home)}, " +
            $"dead-letter {Show(left)}");
        Ensure(left.Intersect(Late).Any(),
            $"the cancel left none of the later messages unmoved, so it stopped nothing: {Show(left)}");
    }

    private static string Show(IEnumerable<string> bodies) =>
        "[" + string.Join(", ", bodies.Order(StringComparer.Ordinal).Select(b => $"'{b}'")) + "]";

    private static string Describe(ListMessageMoveTasksResultEntry? t) =>
        t is null ? "{}" : $"{{Status={t.Status}, TaskHandle={t.TaskHandle}, MaxNumberOfMessagesPerSecond={t.MaxNumberOfMessagesPerSecond}}}";

    /// <summary>(Code, Message) of the ClientError fn raises; a success raises instead.</summary>
    private static async Task<(string?, string?)> Refusal<T>(Func<Task<T>> fn)
        where T : class
    {
        var (answer, error) = await FidelityContext.Capture(fn);
        if (error is not null)
        {
            return (error.Code ?? "", error.Message ?? "");
        }

        throw Fail($"the cancel was accepted where a refusal was expected: {answer}");
    }

    /// <summary>Read until done(value) holds; raise naming the last value when the budget runs out.</summary>
    private static async Task<T> Wait<T>(Func<Task<T>> read, Func<T, bool> done, string what, double budgetSeconds, Func<T, string> show)
    {
        var deadline = FidelityTime.StartNew();
        var value = await read();
        while (!done(value))
        {
            if (deadline.Elapsed > TimeSpan.FromSeconds(budgetSeconds))
            {
                throw Fail($"{what} did not happen within {budgetSeconds}s; last read {show(value)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
            value = await read();
        }

        return value;
    }

    private static async Task<(string Url, string Arn)> Queue(FidelityContext ctx, AmazonSQSClient sqs, string suffix)
    {
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-behav-mvc-") + suffix,
            Tags = new() { ["sim2real"] = "sqs-cancel-finished-move" },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));
        var arn = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes["QueueArn"];
        return (url, arn);
    }

    private static async Task Fill(AmazonSQSClient sqs, string url, string[] bodies)
    {
        for (var start = 0; start < bodies.Length; start += 10)
        {
            var chunk = bodies.Skip(start).Take(10).ToList();
            var output = await sqs.SendMessageBatchAsync(new SendMessageBatchRequest
            {
                QueueUrl = url,
                Entries = chunk.Select((b, i) => new SendMessageBatchRequestEntry { Id = i.ToString(CultureInfo.InvariantCulture), MessageBody = b }).ToList(),
            });
            Ensure((output.Failed ?? []).Count == 0, $"seeding the dead-letter queue failed: {string.Join(", ", (output.Failed ?? []).Select(f => f.Code))}");
        }
    }

    private static async Task<int> Depth(AmazonSQSClient sqs, string url) =>
        int.Parse((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["ApproximateNumberOfMessages"] }))
            .Attributes["ApproximateNumberOfMessages"], CultureInfo.InvariantCulture);

    /// <summary>Every body the queue hands out, hidden as it is read, until expect arrived or empty reads.</summary>
    private static async Task<List<string>> Bodies(AmazonSQSClient sqs, string url, double budgetSeconds, int expect)
    {
        List<string> seen = [];
        var deadline = FidelityTime.StartNew();
        var empty = 0;
        while (seen.Count < expect && empty < 3 && deadline.Elapsed < TimeSpan.FromSeconds(budgetSeconds))
        {
            var got = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2, VisibilityTimeout = 600,
            })).Messages ?? [];
            empty = got.Count > 0 ? 0 : empty + 1;
            seen.AddRange(got.Select(m => m.Body));
        }

        return seen;
    }

    /// <summary>Cancel the move if it still runs, then wait until it settles so its queues can go.</summary>
    private static async Task Stop(AmazonSQSClient sqs, string dlqArn, string handle)
    {
        async Task<ListMessageMoveTasksResultEntry?> NewestTask()
        {
            var results = (await sqs.ListMessageMoveTasksAsync(new ListMessageMoveTasksRequest { SourceArn = dlqArn })).Results ?? [];
            return results.Count > 0 ? results[0] : null;
        }

        var task = await NewestTask();
        if (task?.TaskHandle == handle && task.Status == "RUNNING")
        {
            await sqs.CancelMessageMoveTaskAsync(new CancelMessageMoveTaskRequest { TaskHandle = handle });
        }

        var deadline = FidelityTime.StartNew();
        while (!((await NewestTask())?.Status is { } s && Settled.Contains(s)))
        {
            if (deadline.Elapsed > TimeSpan.FromSeconds(60))
            {
                throw Fail("the move task did not settle within 60s of its cancel");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }
}
