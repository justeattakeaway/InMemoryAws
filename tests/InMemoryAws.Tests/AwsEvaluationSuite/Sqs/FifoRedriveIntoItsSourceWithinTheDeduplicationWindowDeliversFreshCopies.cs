// Translated from behavioral/sqs/check_fifo_redrive_into_its_source_within_the_deduplication_window_delivers_fresh_copies.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.RegularExpressions;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.fifo-redrive-into-its-source-within-the-deduplication-window-delivers-fresh-copies</summary>
[Category("AwsEvaluationSuite")]
public sealed partial class FifoRedriveIntoItsSourceWithinTheDeduplicationWindowDeliversFreshCopies
{
    private const string Check = "fifo-redrive-into-its-source-within-the-deduplication-window-delivers-fresh-copies";
    private const string QueueGone = "AWS.SimpleQueueService.NonExistentQueue";
    private const string GroupId = "ledger-7";

    [GeneratedRegex("^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$")]
    private static partial Regex Uuid();

    /// <summary>
    /// A FIFO DLQ redriven into its source inside the deduplication interval delivers each message as
    /// a fresh copy in its group, deduplicated by its original MessageId, while the producer's own
    /// deduplication id still suppresses a resend.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/SQSDeveloperGuide/sqs-configure-dead-letter-queue-redrive.html
    /// </summary>
    [Test]
    [DisplayName("sqs.fifo-redrive-into-its-source-within-the-deduplication-window-delivers-fresh-copies")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var stem = FidelityContext.UniqueName("sim2real-fifo-redrive-");
        var (dlqUrl, dlqArn) = await FifoQueue(ctx, sqs, stem + "-dl.fifo", []);
        var (srcUrl, _) = await FifoQueue(ctx, sqs, stem + "-src.fifo", new() { ["RedrivePolicy"] = SqsFidelity.RedrivePolicy(dlqArn, 1) });

        var originals = new Dictionary<string, string>();
        foreach (var (body, dedup) in new[] { ("entry-alpha", "dedup-alpha"), ("entry-beta", "dedup-beta") })
        {
            var sent = await sqs.SendMessageAsync(new SendMessageRequest
            {
                QueueUrl = srcUrl, MessageBody = body, MessageGroupId = GroupId, MessageDeduplicationId = dedup,
            });
            Ensure(Uuid().IsMatch(sent.MessageId ?? ""), $"the send of '{body}' answered a MessageId that is not a UUID");
            originals[body] = sent.MessageId!;
        }

        await DeadLetterAll(ctx, sqs, srcUrl, dlqUrl, originals.Count);
        await sqs.StartMessageMoveTaskAsync(new StartMessageMoveTaskRequest { SourceArn = dlqArn });
        var status = await TaskStatus(ctx, sqs, dlqArn);
        Ensure(status == "COMPLETED", $"the move task settled on '{status}', expected COMPLETED");

        var back = await Take(ctx, sqs, srcUrl, originals.Count);
        var backBodies = back.Select(m => m.Body).Order(StringComparer.Ordinal).ToList();
        Ensure(backBodies.SequenceEqual(originals.Keys.Order(StringComparer.Ordinal)),
            $"the source received {SqsFidelity.Repr(backBodies)} after the redrive, expected {SqsFidelity.Repr(originals.Keys.Order(StringComparer.Ordinal))}: " +
            "the producer's deduplication ids must not drop redriven copies");
        foreach (var m in back)
        {
            var attrs = m.Attributes ?? [];
            Ensure(!originals.ContainsValue(m.MessageId), $"'{m.Body}' came back with its original MessageId; a redriven message is a new message");
            Ensure(attrs.GetValueOrDefault("MessageGroupId") == GroupId,
                $"'{m.Body}' came back in group '{attrs.GetValueOrDefault("MessageGroupId")}', expected '{GroupId}'");
            Ensure(attrs.GetValueOrDefault("MessageDeduplicationId") == originals[m.Body],
                $"'{m.Body}' carries a deduplication id that is {(attrs.GetValueOrDefault("MessageDeduplicationId") is null ? "absent" : "not its original MessageId")}");
            Ensure(attrs.GetValueOrDefault("ApproximateReceiveCount") == "1",
                $"'{m.Body}' came back with ApproximateReceiveCount '{attrs.GetValueOrDefault("ApproximateReceiveCount")}'");
        }

        foreach (var m in back)
        {
            await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = srcUrl, ReceiptHandle = m.ReceiptHandle });
        }

        var resent = await sqs.SendMessageAsync(new SendMessageRequest
        {
            QueueUrl = srcUrl, MessageBody = "entry-alpha", MessageGroupId = GroupId, MessageDeduplicationId = "dedup-alpha",
        });
        Ensure(resent.MessageId == originals["entry-alpha"],
            "a resend under the producer's live deduplication id was answered with a new MessageId, not the original send's");
        var late = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = srcUrl, MaxNumberOfMessages = 10, WaitTimeSeconds = 5 })).Messages ?? [];
        Ensure(late.Count == 0, $"the deduplicated resend was enqueued anyway: {SqsFidelity.Repr(late.Select(m => m.Body))}");
    }

    /// <summary><paramref name="capS"/>, or what the runner has left less a margin for cleanup.</summary>
    private static double WaitBudget(FidelityContext ctx, double capS) => Math.Max(5.0, Math.Min(capS, ctx.TimeLeftSeconds - 60));

    private static async Task<(string Url, string Arn)> FifoQueue(FidelityContext ctx, AmazonSQSClient sqs, string name, Dictionary<string, string> extra)
    {
        var attributes = new Dictionary<string, string>(extra) { ["FifoQueue"] = "true" };
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = name, Attributes = attributes, Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(SqsFidelity.Teardown(() => sqs.DeleteQueueAsync(url), QueueGone));
        return (url, await SqsFidelity.QueueArn(sqs, url));
    }

    private static async Task<int> Visible(AmazonSQSClient sqs, string url) =>
        int.Parse((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["ApproximateNumberOfMessages"] }))
            .Attributes["ApproximateNumberOfMessages"], System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Receive the group with zero visibility until all <paramref name="n"/> messages sit in the DLQ.</summary>
    private static async Task DeadLetterAll(FidelityContext ctx, AmazonSQSClient sqs, string srcUrl, string dlqUrl, int n)
    {
        var budget = WaitBudget(ctx, 90);
        var deadline = FidelityTime.StartNew();
        for (var i = 0; i < 10; i++)
        {
            if (await Visible(sqs, dlqUrl) >= n)
            {
                return;
            }

            await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = srcUrl, MaxNumberOfMessages = 10, VisibilityTimeout = 0, WaitTimeSeconds = 1 });
            if (deadline.Elapsed.TotalSeconds > budget)
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }

        throw Fail($"the DLQ shows {await Visible(sqs, dlqUrl)} message(s), expected {n} dead-lettered");
    }

    /// <summary>Poll the DLQ's newest move task until it reaches a terminal status.</summary>
    private static async Task<string?> TaskStatus(FidelityContext ctx, AmazonSQSClient sqs, string dlqArn)
    {
        var budget = WaitBudget(ctx, 180);
        var deadline = FidelityTime.StartNew();
        while (true)
        {
            var results = (await sqs.ListMessageMoveTasksAsync(new ListMessageMoveTasksRequest { SourceArn = dlqArn })).Results ?? [];
            var status = results.Count > 0 ? results[0].Status : null;
            if (status is "COMPLETED" or "FAILED" or "CANCELLED" || deadline.Elapsed.TotalSeconds > budget)
            {
                return status;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>Receive up to <paramref name="n"/> messages with every system attribute, hiding each for a minute.</summary>
    private static async Task<List<Message>> Take(FidelityContext ctx, AmazonSQSClient sqs, string url, int n)
    {
        List<Message> taken = [];
        var budget = WaitBudget(ctx, 90);
        var deadline = FidelityTime.StartNew();
        while (taken.Count < n && deadline.Elapsed.TotalSeconds < budget)
        {
            taken.AddRange((await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 10, VisibilityTimeout = 60, WaitTimeSeconds = 2, MessageSystemAttributeNames = ["All"],
            })).Messages ?? []);
        }

        return taken;
    }
}
