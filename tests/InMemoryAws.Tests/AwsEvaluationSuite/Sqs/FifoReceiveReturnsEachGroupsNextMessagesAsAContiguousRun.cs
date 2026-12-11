// Translated from behavioral/sqs/check_fifo_receive_returns_each_groups_next_messages_as_a_contiguous_run.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.fifo-receive-returns-each-groups-next-messages-as-a-contiguous-run</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoReceiveReturnsEachGroupsNextMessagesAsAContiguousRun
{
    private const string Check = "fifo-receive-returns-each-groups-next-messages-as-a-contiguous-run";
    private static readonly string[] Groups = ["alpha", "beta"];
    private const int PerGroup = 3;
    private const string Missing = "AWS.SimpleQueueService.NonExistentQueue";

    /// <summary>
    /// With two FIFO groups interleaved on a queue, each ReceiveMessage returns of a group only
    /// that group's next waiting messages in send order, never skipping or repeating one, and
    /// deleting each response's messages releases the rest until both groups drain.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/SQSDeveloperGuide/FIFO-queues-understanding-logic.html
    /// </summary>
    [Test]
    [DisplayName("sqs.fifo-receive-returns-each-groups-next-messages-as-a-contiguous-run")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-behav-fcrun-") + ".fifo",
            // Long enough that a received message leaves flight only by its delete, so no
            // redelivery can put an earlier message back ahead of a group's next run.
            Attributes = new() { ["FifoQueue"] = "true", ["VisibilityTimeout"] = "600" },
            Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(url), Missing));

        var tag = Guid.NewGuid().ToString("N")[..10];
        var sent = Groups.ToDictionary(g => g, g => Enumerable.Range(0, PerGroup).Select(i => $"{g}-{tag}-{i}").ToList());
        // Sent alternately, so the queue holds alpha-0, beta-0, alpha-1, beta-1, ...
        for (var i = 0; i < PerGroup; i++)
        {
            foreach (var g in Groups)
            {
                await sqs.SendMessageAsync(new SendMessageRequest
                {
                    QueueUrl = url,
                    MessageBody = sent[g][i],
                    MessageGroupId = g,
                    MessageDeduplicationId = $"{tag}-{g}-{i}",
                });
            }
        }

        var waiting = sent.ToDictionary(kv => kv.Key, kv => kv.Value.ToList());
        List<List<(string Group, string Body)>> responses = [];
        var deadline = FidelityTime.StartNew();
        var wait = Remaining(ctx, 60);
        while (waiting.Values.Any(w => w.Count > 0) && deadline.Elapsed.TotalSeconds < wait)
        {
            var msgs = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url,
                MaxNumberOfMessages = 10,
                WaitTimeSeconds = 2,
                MessageSystemAttributeNames = ["MessageGroupId"],
            })).Messages ?? [];
            if (msgs.Count == 0)
            {
                continue;
            }

            var pairs = msgs.Select(m => (Group: m.Attributes["MessageGroupId"], m.Body)).ToList();
            responses.Add(pairs);
            foreach (var g in pairs.Select(p => p.Group).Distinct().Order(StringComparer.Ordinal))
            {
                var runOfGroup = pairs.Where(p => p.Group == g).Select(p => p.Body).ToList();
                var waitingOfGroup = waiting.GetValueOrDefault(g) ?? [];
                var head = waitingOfGroup.Take(runOfGroup.Count).ToList();
                Ensure(runOfGroup.SequenceEqual(head),
                    $"a response carried [{string.Join(", ", runOfGroup)}] of group '{g}' while [{string.Join(", ", waitingOfGroup)}] " +
                    "were waiting; a receive returns a group's next messages in send order");
                waiting[g] = waiting[g].Skip(runOfGroup.Count).ToList();
            }

            var done = await sqs.DeleteMessageBatchAsync(new DeleteMessageBatchRequest
            {
                QueueUrl = url,
                Entries = [.. msgs.Select((m, n) => new DeleteMessageBatchRequestEntry { Id = n.ToString(System.Globalization.CultureInfo.InvariantCulture), ReceiptHandle = m.ReceiptHandle })],
            });
            Ensure(done.Failed is null or { Count: 0 },
                $"deleting a received batch failed: [{string.Join(", ", (done.Failed ?? []).Select(f => (f.Id, f.Code, f.Message)))}]");
        }

        Ensure(!waiting.Values.Any(w => w.Count > 0),
            $"after responses [{string.Join(", ", responses.Select(r => $"[{string.Join(", ", r)}]"))}] the groups still held " +
            $"{{{string.Join(", ", waiting.Select(kv => $"'{kv.Key}': [{string.Join(", ", kv.Value)}]"))}}}; deleting each " +
            "response's messages releases every group's remaining ones");

        // Every message was received once and deleted, so the queue holds none.
        var want = new Dictionary<string, string> { ["ApproximateNumberOfMessages"] = "0", ["ApproximateNumberOfMessagesNotVisible"] = "0" };
        Dictionary<string, string> counts = [];
        deadline = FidelityTime.StartNew();
        wait = Remaining(ctx, 60);
        while (deadline.Elapsed.TotalSeconds < wait)
        {
            counts = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = [.. want.Keys.Order(StringComparer.Ordinal)] })).Attributes ?? [];
            if (SameCounts(counts, want))
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        Ensure(SameCounts(counts, want), $"queue counters were {{{string.Join(", ", counts)}}}, expected {{{string.Join(", ", want)}}}");
    }

    private static bool SameCounts(Dictionary<string, string> counts, Dictionary<string, string> want) =>
        counts.Count == want.Count && want.All(kv => counts.GetValueOrDefault(kv.Key) == kv.Value);

    /// <summary>Seconds a wait may take: <paramref name="capS"/>, or less when the runner has less time left.</summary>
    private static double Remaining(FidelityContext ctx, double capS) =>
        Math.Max(1.0, Math.Min(capS, ctx.TimeLeftSeconds - 5.0));

    /// <summary>Run <paramref name="undo"/>; only the named not-found codes count as already gone.</summary>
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
