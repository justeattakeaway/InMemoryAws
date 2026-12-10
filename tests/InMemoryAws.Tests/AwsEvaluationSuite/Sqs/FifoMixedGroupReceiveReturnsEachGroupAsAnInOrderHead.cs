// Translated from behavioral/sqs/check_fifo_mixed_group_receive_returns_each_group_as_an_in_order_head.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.fifo-mixed-group-receive-returns-each-group-as-an-in-order-head</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoMixedGroupReceiveReturnsEachGroupAsAnInOrderHead
{
    private const string Check = "fifo-mixed-group-receive-returns-each-group-as-an-in-order-head";

    private static readonly (string Group, int Size)[] GroupSizes = [("alpha", 4), ("bravo", 3), ("charlie", 3), ("delta", 2)];

    // Fewer than the group count, so a capped first receive always leaves a group visible.
    private const int FirstCap = 3;
    private const int MaxRounds = 10;

    /// <summary>
    /// A FIFO receive over interleaved groups returns, per group, the next messages in send order,
    /// mixes groups that each hold fewer than 10 messages, and never returns more of a group whose
    /// earlier messages are still in flight.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/SQSDeveloperGuide/FIFO-queues-understanding-logic.html
    /// </summary>
    [Test]
    [DisplayName("sqs.fifo-mixed-group-receive-returns-each-group-as-an-in-order-head")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-fifomix-") + ".fifo",
            Attributes = new() { ["FifoQueue"] = "true", ["VisibilityTimeout"] = "120" },
            Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(DropQueue(sqs, url));

        var runId = Guid.NewGuid().ToString("N")[..10];
        var sentBodies = GroupSizes.ToDictionary(
            gs => gs.Group, gs => Enumerable.Range(0, gs.Size).Select(i => $"{runId}|{gs.Group}|{i}").ToList());
        var expectedAll = sentBodies.Values.SelectMany(b => b).Order(StringComparer.Ordinal).ToList();
        var longest = GroupSizes.Max(gs => gs.Size);
        // Interleave the groups on send: alpha-0, bravo-0, charlie-0, alpha-1, ...
        for (var i = 0; i < longest; i++)
        {
            foreach (var (group, _) in GroupSizes)
            {
                var bodies = sentBodies[group];
                if (i < bodies.Count)
                {
                    await sqs.SendMessageAsync(new SendMessageRequest
                    {
                        QueueUrl = url,
                        MessageBody = bodies[i],
                        MessageGroupId = group,
                        MessageDeduplicationId = $"{runId}-{group}-{i}",
                    });
                }
            }
        }

        var pending = sentBodies.ToDictionary(kv => kv.Key, kv => kv.Value.ToList());
        List<string> received = [];
        var widest = 0;

        // Hold leg: a capped receive holds at most FirstCap groups; the rest stay deliverable.
        var first = await Batch(sqs, url, FirstCap);
        Ensure(first.Count > 0, "a receive on a FIFO queue holding visible messages returned none");
        Ensure(first.Count <= FirstCap, $"receive capped at {FirstCap} returned {first.Count} messages");
        var held = TakeHeads(first, pending, [], "capped first receive");
        widest = Math.Max(widest, held.Count);
        var second = await Batch(sqs, url);
        Ensure(second.Count > 0,
            $"receive while group(s) [{string.Join(", ", held.Order(StringComparer.Ordinal))}] were in flight returned nothing, though " +
            $"group(s) [{string.Join(", ", pending.Keys.Where(g => !held.Contains(g)).Order(StringComparer.Ordinal))}] still had visible messages");
        var freed = TakeHeads(second, pending, held, "receive with groups held");
        widest = Math.Max(widest, freed.Count);
        foreach (var m in first.Concat(second))
        {
            await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
            received.Add(m.Body);
        }

        for (var roundNo = 0; roundNo < MaxRounds; roundNo++)
        {
            if (!pending.Values.Any(b => b.Count > 0))
            {
                break;
            }

            var batch = await Batch(sqs, url);
            widest = Math.Max(widest, TakeHeads(batch, pending, [], $"drain receive {roundNo}").Count);
            foreach (var m in batch)
            {
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
                received.Add(m.Body);
            }
        }

        var leftover = pending.Where(kv => kv.Value.Count > 0).ToList();
        Ensure(leftover.Count == 0,
            $"messages never received after {MaxRounds} receives: {{{string.Join(", ", leftover.Select(kv => $"{kv.Key}: [{string.Join(", ", kv.Value)}]"))}}}");
        Ensure(received.Order(StringComparer.Ordinal).SequenceEqual(expectedAll),
            $"received [{string.Join(", ", received.Order(StringComparer.Ordinal))}], expected each sent body exactly once [{string.Join(", ", expectedAll)}]");
        Ensure(widest > 1,
            "no receive returned more than one message group, though every group held fewer than " +
            "10 messages");
    }

    private static Func<Task> DropQueue(AmazonSQSClient sqs, string url)
        => async () =>
        {
            var error = await FidelityContext.CaptureError(() => sqs.DeleteQueueAsync(url));
            if (error is not null && error.Code != "AWS.SimpleQueueService.NonExistentQueue")
            {
                throw error.Exception;
            }
        };

    private static async Task<List<Message>> Batch(AmazonSQSClient sqs, string url, int limit = 10) =>
        (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
        {
            QueueUrl = url,
            MaxNumberOfMessages = limit,
            WaitTimeSeconds = 5,
            MessageSystemAttributeNames = ["MessageGroupId"],
        })).Messages ?? [];

    /// <summary>Check each group's share of <paramref name="batch"/> is the in-order head of what it still owes.</summary>
    private static HashSet<string> TakeHeads(List<Message> batch, Dictionary<string, List<string>> pending, HashSet<string> held, string label)
    {
        var perGroup = new Dictionary<string, List<string>>();
        foreach (var m in batch)
        {
            var group = m.Attributes["MessageGroupId"];
            Ensure(m.Body.Split('|')[1] == group, $"{label}: body '{m.Body}' came back under MessageGroupId '{group}'");
            if (!perGroup.TryGetValue(group, out var list))
            {
                perGroup[group] = list = [];
            }

            list.Add(m.Body);
        }

        var clash = perGroup.Keys.Where(held.Contains).Order(StringComparer.Ordinal).ToList();
        Ensure(clash.Count == 0,
            $"{label}: returned more of group(s) [{string.Join(", ", clash)}] while earlier messages of them were " +
            $"still in flight; batch was [{string.Join(", ", batch.Select(m => m.Body))}]");
        foreach (var (group, bodies) in perGroup)
        {
            var owed = pending[group];
            var head = owed.Take(bodies.Count).ToList();
            Ensure(bodies.SequenceEqual(head),
                $"{label}: group '{group}' came back as [{string.Join(", ", bodies)}], expected its next " +
                $"{bodies.Count} in send order [{string.Join(", ", head)}]");
            owed.RemoveRange(0, bodies.Count);
        }

        return [.. perGroup.Keys];
    }
}
