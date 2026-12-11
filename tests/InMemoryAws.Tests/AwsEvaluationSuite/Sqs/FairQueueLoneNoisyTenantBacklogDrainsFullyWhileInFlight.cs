// Translated from behavioral/sqs/check_fair_queue_lone_noisy_tenant_backlog_drains_fully_while_in_flight.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.fair-queue-lone-noisy-tenant-backlog-drains-fully-while-in-flight</summary>
[Category("AwsEvaluationSuite")]
public sealed class FairQueueLoneNoisyTenantBacklogDrainsFullyWhileInFlight
{
    private const string Check = "fair-queue-lone-noisy-tenant-backlog-drains-fully-while-in-flight";
    private const string Noisy = "tenant-noisy";
    private const string Quiet = "tenant-quiet";
    private const int Backlog = 20;

    /// <summary>
    /// On a standard queue, one tenant holding every message in flight is still served its whole
    /// backlog while no other tenant has a message waiting, and a quiet tenant's later message is
    /// delivered beside that in-flight backlog.
    /// </summary>
    [Test]
    [DisplayName("sqs.fair-queue-lone-noisy-tenant-backlog-drains-fully-while-in-flight")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-fairq-"), Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));

        var backlog = Enumerable.Range(0, Backlog).Select(i => $"noisy-{i:00}").ToList();
        for (var start = 0; start < Backlog; start += 10)
        {
            var sent = await sqs.SendMessageBatchAsync(new SendMessageBatchRequest
            {
                QueueUrl = url,
                Entries = [.. Enumerable.Range(start, 10).Select(i => new SendMessageBatchRequestEntry
                {
                    Id = i.ToString(System.Globalization.CultureInfo.InvariantCulture), MessageBody = backlog[i], MessageGroupId = Noisy,
                })],
            });
            Ensure((sent.Failed ?? []).Count == 0 && (sent.Successful ?? []).Count == 10,
                $"batch from entry {start}: Successful={(sent.Successful ?? []).Count} " +
                $"Failed=[{string.Join(", ", (sent.Failed ?? []).Select(f => $"{f.Id}:{f.Code}"))}]");
        }

        await Settle(ctx, sqs, url, (Backlog, 0), "after sending the noisy backlog");

        var held = await Take(ctx, sqs, url, Backlog);
        var heldBodies = held.Keys.Order(StringComparer.Ordinal).ToList();
        Ensure(heldBodies.SequenceEqual(backlog),
            $"with only the noisy tenant queued, every one of its {Backlog} messages must be " +
            $"receivable while the rest stay in flight; held {held.Count}: [{string.Join(", ", heldBodies)}]");
        var groups = held.Values.Select(a => a.GetValueOrDefault("MessageGroupId")).ToHashSet();
        Ensure(groups.SetEquals([Noisy]), $"held messages carried MessageGroupId values {{{string.Join(", ", groups)}}}");
        await Settle(ctx, sqs, url, (0, Backlog), "with the whole noisy backlog in flight");

        await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = "quiet-00", MessageGroupId = Quiet });
        var quiet = await Take(ctx, sqs, url, 1);
        Ensure(quiet.Keys.SequenceEqual(["quiet-00"]),
            "the quiet tenant's message must be delivered while the noisy backlog stays in flight; " +
            $"received [{string.Join(", ", quiet.Keys.Order(StringComparer.Ordinal))}]");
        Ensure(quiet["quiet-00"].GetValueOrDefault("MessageGroupId") == Quiet,
            $"quiet message surfaced MessageGroupId '{quiet["quiet-00"].GetValueOrDefault("MessageGroupId")}'");
        await Settle(ctx, sqs, url, (0, Backlog + 1), "with the quiet message also in flight");
    }

    /// <summary>Seconds a wait may take: ``cap_s``, cut to the runner's time left less a margin.</summary>
    private static double Remaining(FidelityContext ctx, double capS) => Math.Max(1.0, Math.Min(capS, ctx.TimeLeftSeconds - 15.0));

    private static async Task<(int, int)> Counts(AmazonSQSClient sqs, string url)
    {
        var attrs = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest
        {
            QueueUrl = url, AttributeNames = ["ApproximateNumberOfMessages", "ApproximateNumberOfMessagesNotVisible"],
        })).Attributes;
        return (int.Parse(attrs["ApproximateNumberOfMessages"], System.Globalization.CultureInfo.InvariantCulture),
            int.Parse(attrs["ApproximateNumberOfMessagesNotVisible"], System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>Poll the (visible, in-flight) counters until they read ``want``; raise naming the last read.</summary>
    private static async Task Settle(FidelityContext ctx, AmazonSQSClient sqs, string url, (int, int) want, string when)
    {
        var deadline = FidelityTime.StartNew();
        var limit = TimeSpan.FromSeconds(Remaining(ctx, 90));
        while (true)
        {
            var got = await Counts(sqs, url);
            if (got == want)
            {
                return;
            }

            if (deadline.Elapsed > limit)
            {
                throw Fail($"{when}: (visible, in flight) stayed {got}, expected {want}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>Receive without deleting until ``want`` distinct bodies are held in flight.</summary>
    private static async Task<Dictionary<string, Dictionary<string, string>>> Take(FidelityContext ctx, AmazonSQSClient sqs, string url, int want)
    {
        var held = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        var deadline = FidelityTime.StartNew();
        var limit = TimeSpan.FromSeconds(Remaining(ctx, 90));
        while (held.Count < want && deadline.Elapsed < limit)
        {
            foreach (var m in (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url,
                MaxNumberOfMessages = 10,
                WaitTimeSeconds = 5,
                VisibilityTimeout = 600,
                MessageSystemAttributeNames = ["MessageGroupId"],
            })).Messages ?? [])
            {
                held[m.Body] = m.Attributes ?? [];
            }
        }

        return held;
    }
}
