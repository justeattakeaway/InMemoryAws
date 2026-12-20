// Translated from behavioral/sqs/check_fifo_dlq_redrive_returns_a_group_to_its_fifo_source_in_order_as_new_messages.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.RegularExpressions;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.fifo-dlq-redrive-returns-a-group-to-its-fifo-source-in-order-as-new-messages</summary>
[Category("AwsEvaluationSuite")]
public sealed partial class FifoDlqRedriveReturnsAGroupToItsFifoSourceInOrderAsNewMessages
{
    private const string Check = "fifo-dlq-redrive-returns-a-group-to-its-fifo-source-in-order-as-new-messages";
    private const string GroupId = "ledger-7";
    private static readonly string[] Bodies = ["entry-alpha", "entry-bravo", "entry-charlie"];

    [GeneratedRegex("^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$")]
    private static partial Regex Uuid();

    [GeneratedRegex("^[A-Za-z0-9+/=_-]{16,}$")]
    private static partial Regex Token();

    /// <summary>
    /// Redriving a FIFO dead-letter queue to its FIFO source returns a group's messages in their
    /// original order, still in their group, as new messages that start a fresh receive count.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/SQSDeveloperGuide/sqs-configure-dead-letter-queue-redrive.html
    /// </summary>
    [Test]
    [DisplayName("sqs.fifo-dlq-redrive-returns-a-group-to-its-fifo-source-in-order-as-new-messages")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var dlqUrl = await Fifo(ctx, sqs, FidelityContext.UniqueName("sim2real-fredr-dlq-") + ".fifo", []);
        var dlqArn = await SqsFidelity.QueueArn(sqs, dlqUrl);
        var srcUrl = await Fifo(ctx, sqs, FidelityContext.UniqueName("sim2real-fredr-src-") + ".fifo",
            new() { ["RedrivePolicy"] = SqsFidelity.RedrivePolicy(dlqArn, 1) });
        List<string> sentIds = [];
        for (var i = 0; i < Bodies.Length; i++)
        {
            var sent = await sqs.SendMessageAsync(new SendMessageRequest
            {
                QueueUrl = srcUrl, MessageBody = Bodies[i], MessageGroupId = GroupId, MessageDeduplicationId = $"seed-{i}",
            });
            Ensure(sent.MessageId is not null && Uuid().IsMatch(sent.MessageId), $"SendMessage {i} returned MessageId '{sent.MessageId}', not a UUID");
            sentIds.Add(sent.MessageId);
        }

        Ensure(sentIds.Distinct().Count() == Bodies.Length, $"{sentIds.Distinct().Count()} distinct ids for 3 sends");
        var first = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
        {
            QueueUrl = srcUrl, MaxNumberOfMessages = 10, WaitTimeSeconds = 5, VisibilityTimeout = 0,
        })).Messages ?? [];
        Ensure(first.Select(m => m.Body).SequenceEqual(Bodies),
            $"first receive from the source returned {SqsFidelity.Repr(first.Select(m => m.Body))}, sent {SqsFidelity.Repr(Bodies)}");

        // Each message has used its one allowed receive; the next receive attempts move them aside.
        async Task<(string, string)> DeadLettered()
        {
            await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = srcUrl, MaxNumberOfMessages = 10, WaitTimeSeconds = 1 });
            return await SqsFidelity.Counts(sqs, dlqUrl);
        }

        await Poll(ctx, DeadLettered, ("3", "0"), "dead-letter queue (visible, in flight)");
        await Poll(ctx, () => SqsFidelity.Counts(sqs, srcUrl), ("0", "0"), "source queue after the move");
        var handle = (await sqs.StartMessageMoveTaskAsync(new StartMessageMoveTaskRequest { SourceArn = dlqArn })).TaskHandle;
        Ensure(handle is not null && Token().IsMatch(handle),
            $"StartMessageMoveTask returned TaskHandle of length {handle?.Length ?? 0}, not an opaque token");

        // The dead-letter queue is new, so the one task it lists is the one just started; a finished
        // task no longer lists its handle, so the listing must hold exactly one task.
        async Task<(string, int?)?> Task()
        {
            var rows = (await sqs.ListMessageMoveTasksAsync(new ListMessageMoveTasksRequest { SourceArn = dlqArn, MaxResults = 10 })).Results ?? [];
            Ensure(rows.Count <= 1, $"the new dead-letter queue lists {rows.Count} move tasks");
            if (rows.Count == 0 || rows[0].Status == "RUNNING")
            {
                return null;
            }

            return (rows[0].Status, (int?)rows[0].ApproximateNumberOfMessagesMoved);
        }

        await Poll(ctx, Task, ("COMPLETED", (int?)3), "message move task (status, moved)", budgetS: 300.0);
        var back = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
        {
            QueueUrl = srcUrl, MaxNumberOfMessages = 10, WaitTimeSeconds = 5, MessageSystemAttributeNames = ["MessageGroupId", "ApproximateReceiveCount"],
        })).Messages ?? [];
        Ensure(back.Select(m => m.Body).SequenceEqual(Bodies),
            $"redriven group came back as {SqsFidelity.Repr(back.Select(m => m.Body))}, expected {SqsFidelity.Repr(Bodies)} in order");
        var groups = back.Select(m => m.Attributes?.GetValueOrDefault("MessageGroupId")).ToHashSet();
        Ensure(groups.SetEquals([GroupId]), $"redriven messages carry groups {SqsFidelity.Repr(groups.Select(g => g ?? "None").Order(StringComparer.Ordinal))}");
        var counts = back.Select(m => m.Attributes?.GetValueOrDefault("ApproximateReceiveCount")).ToList();
        Ensure(counts.SequenceEqual(["1", "1", "1"]), $"redriven messages report receive counts {SqsFidelity.Repr(counts)}");
        var reused = back.Select(m => m.MessageId).Where(sentIds.Contains).ToList();
        Ensure(reused.Count == 0, $"{reused.Count} redriven message(s) kept an original MessageId");
        Ensure(back.Select(m => m.MessageId).Distinct().Count() == 3, "redriven messages share a MessageId");
        foreach (var m in back)
        {
            await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = srcUrl, ReceiptHandle = m.ReceiptHandle });
        }

        await Poll(ctx, () => SqsFidelity.Counts(sqs, dlqUrl), ("0", "0"), "dead-letter queue after the redrive");
        await Poll(ctx, () => SqsFidelity.Counts(sqs, srcUrl), ("0", "0"), "source queue after deleting the group");
    }

    private static async Task<string> Fifo(FidelityContext ctx, AmazonSQSClient sqs, string name, Dictionary<string, string> attrs)
    {
        var attributes = new Dictionary<string, string>(attrs) { ["FifoQueue"] = "true" };
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = name, Attributes = attributes, Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(SqsFidelity.DropQueue(sqs, url));
        return url;
    }

    private static Task<T> Poll<T>(FidelityContext ctx, Func<Task<T>> read, T want, string what, double budgetS = 120.0) =>
        SqsFidelity.Poll(read, want, what, Math.Min(budgetS, Math.Max(ctx.TimeLeftSeconds - 30, 5)));
}
