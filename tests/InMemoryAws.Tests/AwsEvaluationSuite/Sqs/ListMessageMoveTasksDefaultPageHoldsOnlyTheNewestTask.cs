// Translated from behavioral/sqs/check_list_message_move_tasks_default_page_holds_only_the_newest_task.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using System.Globalization;
using System.Text.Json;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.list-message-move-tasks-default-page-holds-only-the-newest-task</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListMessageMoveTasksDefaultPageHoldsOnlyTheNewestTask
{
    private static readonly HashSet<string> Settled = ["COMPLETED", "CANCELLED", "FAILED"];

    // Each move runs at its own rate, so a listed entry names its task.
    private static readonly (int Rate, string[] Bodies)[] Moves =
    [
        (5, [.. Enumerable.Range(0, 2).Select(i => $"older-move-{i}")]),
        (7, [.. Enumerable.Range(0, 3).Select(i => $"newer-move-{i}")]),
    ];

    /// <summary>
    /// ListMessageMoveTasks with no MaxResults lists only the newest move; MaxResults=10 lists every
    /// move newest first, each with its own rate and, once finished, no TaskHandle.
    /// Redriving loses and duplicates no message.
    /// </summary>
    [Test]
    [DisplayName("sqs.list-message-move-tasks-default-page-holds-only-the-newest-task")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var (dlqUrl, dlqArn) = await MakeQueue(ctx, sqs, "-dlq");
        var (homeUrl, homeArn) = await MakeQueue(ctx, sqs, "-home");
        await sqs.SetQueueAttributesAsync(homeUrl, new Dictionary<string, string>
        {
            ["RedrivePolicy"] = JsonSerializer.Serialize(new Dictionary<string, object> { ["deadLetterTargetArn"] = dlqArn, ["maxReceiveCount"] = 2 }),
        });

        var fresh = await sqs.ListMessageMoveTasksAsync(new ListMessageMoveTasksRequest { SourceArn = dlqArn });
        Ensure((fresh.Results ?? []).Count == 0, $"a queue never redriven must list no moves: {Show(fresh.Results ?? [])}");

        foreach (var (rate, bodies) in Moves)
        {
            var output = await sqs.SendMessageBatchAsync(new SendMessageBatchRequest
            {
                QueueUrl = dlqUrl,
                Entries = bodies.Select((b, i) => new SendMessageBatchRequestEntry { Id = i.ToString(CultureInfo.InvariantCulture), MessageBody = b }).ToList(),
            });
            Ensure((output.Failed ?? []).Count == 0, $"seeding the dead-letter queue failed: {string.Join(", ", (output.Failed ?? []).Select(f => f.Code))}");
            await Until(() => Visible(sqs, dlqUrl), n => n >= bodies.Length,
                $"{bodies.Length} messages becoming visible", 60, n => n.ToString(CultureInfo.InvariantCulture));
            await sqs.StartMessageMoveTaskAsync(new StartMessageMoveTaskRequest
            {
                SourceArn = dlqArn, DestinationArn = homeArn, MaxNumberOfMessagesPerSecond = rate,
            });
            await Until(
                async () => ((await sqs.ListMessageMoveTasksAsync(new ListMessageMoveTasksRequest { SourceArn = dlqArn })).Results ?? []).FirstOrDefault(),
                t => t?.MaxNumberOfMessagesPerSecond == rate && t.Status is { } s && Settled.Contains(s),
                $"the move at rate {rate} settling", 120, t => t is null ? "{}" : Summary(t));
        }

        var page = (await sqs.ListMessageMoveTasksAsync(new ListMessageMoveTasksRequest { SourceArn = dlqArn })).Results ?? [];
        var want = Moves.AsEnumerable().Reverse().Select(m => Summary("COMPLETED", m.Rate, dlqArn, homeArn, false)).ToList();
        Ensure(page.Select(Summary).SequenceEqual(want.Take(1)),
            $"the default page must hold only the newest move [{want[0]}], got " +
            $"{Show(page)}");

        var full = (await sqs.ListMessageMoveTasksAsync(new ListMessageMoveTasksRequest { SourceArn = dlqArn, MaxResults = 10 })).Results ?? [];
        Ensure(full.Select(Summary).SequenceEqual(want),
            $"MaxResults=10 must list both moves newest first as [{string.Join(", ", want)}], got " +
            $"{Show(full)}");
        var stamps = full.Select(t => t.StartedTimestamp).ToList();
        Ensure(stamps.All(s => s is not null) && stamps[0] >= stamps[1],
            $"the listed moves must carry start times newest first, got [{string.Join(", ", stamps)}]");

        var expected = Moves.SelectMany(m => m.Bodies).Order(StringComparer.Ordinal).ToList();
        var home = await HideAll(sqs, homeUrl, expected.Count, 60);
        var left = await HideAll(sqs, dlqUrl, expected.Count - home.Count, 30);
        Ensure(home.Count > 0, $"no redriven message reached the destination; dead-letter queue holds {Bodies(left)}");
        Ensure(home.Concat(left).Order(StringComparer.Ordinal).SequenceEqual(expected),
            $"every message must sit in exactly one queue after the moves: destination " +
            $"{Bodies(home.Order(StringComparer.Ordinal))}, dead-letter {Bodies(left.Order(StringComparer.Ordinal))}");
    }

    private static string Bodies(IEnumerable<string> bodies) => "[" + string.Join(", ", bodies.Select(b => $"'{b}'")) + "]";

    private static string Show(List<ListMessageMoveTasksResultEntry> entries) => "[" + string.Join(", ", entries.Select(Summary)) + "]";

    private static string Summary(ListMessageMoveTasksResultEntry entry) =>
        Summary(entry.Status, entry.MaxNumberOfMessagesPerSecond, entry.SourceArn, entry.DestinationArn, entry.TaskHandle is not null);

    private static string Summary(string? status, int? rate, string? source, string? destination, bool hasHandle) =>
        $"('{status}', {rate?.ToString(CultureInfo.InvariantCulture) ?? "None"}, '{source}', '{destination}', {(hasHandle ? "True" : "False")})";

    /// <summary>Read until done(value) holds; raise naming the last value when the budget runs out.</summary>
    private static async Task<T> Until<T>(Func<Task<T>> read, Func<T, bool> done, string what, double budgetSeconds, Func<T, string> show)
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

    private static async Task<(string Url, string Arn)> MakeQueue(FidelityContext ctx, AmazonSQSClient sqs, string suffix)
    {
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-behav-mvl-") + suffix,
            Tags = new() { ["sim2real"] = "sqs-move-task-listing" },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));
        var arn = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes["QueueArn"];
        return (url, arn);
    }

    private static async Task<int> Visible(AmazonSQSClient sqs, string url) =>
        int.Parse((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["ApproximateNumberOfMessages"] }))
            .Attributes["ApproximateNumberOfMessages"], CultureInfo.InvariantCulture);

    /// <summary>Bodies received, each hidden on arrival, until expect arrived or three empty reads.</summary>
    private static async Task<List<string>> HideAll(AmazonSQSClient sqs, string url, int expect, double budgetSeconds)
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
}
