// Translated from behavioral/sqs/check_message_move_task_returns_a_dead_lettered_message_with_its_typed_attributes_and_digest.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.message-move-task-returns-a-dead-lettered-message-with-its-typed-attributes-and-digest</summary>
[Category("AwsEvaluationSuite")]
public sealed class MessageMoveTaskReturnsADeadLetteredMessageWithItsTypedAttributesAndDigest
{
    private const string Check = "message-move-task-returns-a-dead-lettered-message-with-its-typed-attributes-and-digest";
    private const string Gone = "AWS.SimpleQueueService.NonExistentQueue";
    private const string Body = "order 7 \u00e9\t\U0001f4e6";

    private static Dictionary<string, MessageAttributeValue> Attrs() => new()
    {
        ["note"] = new() { DataType = "String", StringValue = "edge \ud7ff\ue000 \U00010000" },
        ["doc"] = new() { DataType = "String.json", StringValue = "{\"k\": [1, 2]}" },
        ["qty"] = new() { DataType = "Number", StringValue = "42" },
        ["raw"] = new() { DataType = "Binary", BinaryValue = new MemoryStream([0x00, 0x7f, 0x80, 0xff]) },
        ["gz"] = new() { DataType = "Binary.gz", BinaryValue = new MemoryStream([0x1f, 0x8b, 0x08, 0x00]) },
    };

    /// <summary>
    /// A message dead-lettered after its receive limit and moved back by a message move task
    /// arrives at its source queue with the same body, every typed and custom-typed attribute
    /// byte-exact, and the attribute digest the original send reported.
    /// </summary>
    [Test]
    [DisplayName("sqs.message-move-task-returns-a-dead-lettered-message-with-its-typed-attributes-and-digest")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var dlqUrl = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-mvdlq-"), Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(SqsFidelity.Teardown(() => sqs.DeleteQueueAsync(dlqUrl), Gone));
        var dlqArn = await SqsFidelity.QueueArn(sqs, dlqUrl);
        var redrive = $"{{\"deadLetterTargetArn\": \"{dlqArn}\", \"maxReceiveCount\": \"1\"}}";
        var srcUrl = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-mvsrc-"), Attributes = new() { ["RedrivePolicy"] = redrive },
            Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(SqsFidelity.Teardown(() => sqs.DeleteQueueAsync(srcUrl), Gone));

        var sent = await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = srcUrl, MessageBody = Body, MessageAttributes = Attrs() });
        var first = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
        {
            QueueUrl = srcUrl, WaitTimeSeconds = 10, VisibilityTimeout = 1, MessageAttributeNames = ["All"],
        })).Messages ?? [];
        Ensure(first.Select(m => m.MessageId).SequenceEqual([sent.MessageId]),
            $"the first receive returned {SqsFidelity.Repr(first.Select(m => m.MessageId))}, expected the one sent message");

        // Once its one allowed receive has lapsed, the next receive attempt dead-letters it.
        var deadline = FidelityTime.StartNew();
        var budget = WaitS(ctx, 90);
        while (await VisibleIn(sqs, dlqUrl) == 0)
        {
            var again = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = srcUrl, WaitTimeSeconds = 1 })).Messages ?? [];
            Ensure(again.Count == 0, $"the source handed the message out past maxReceiveCount: {SqsFidelity.Repr(again.Select(m => m.MessageId))}");
            Ensure(deadline.Elapsed.TotalSeconds < budget, "the message never reached the dead-letter queue");
            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }

        ctx.OnCleanup(() => SettleTasks(sqs, dlqArn, 60));
        await sqs.StartMessageMoveTaskAsync(new StartMessageMoveTaskRequest { SourceArn = dlqArn });
        deadline = FidelityTime.StartNew();
        budget = WaitS(ctx, 150);
        while (true)
        {
            var status = (await Tasks(sqs, dlqArn)).Select(t => t.Status).ToList();
            if (status.Count > 0 && status[0] == "COMPLETED")
            {
                break;
            }

            Ensure(status.Count > 0 && status[0] == "RUNNING", $"the move task ended as {SqsFidelity.Repr(status)}");
            Ensure(deadline.Elapsed.TotalSeconds < budget, $"the move task was still {SqsFidelity.Repr(status)} at its deadline");
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        var moved = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = srcUrl, WaitTimeSeconds = 10, MessageAttributeNames = ["All"] })).Messages ?? [];
        Ensure(moved.Count == 1, $"the source queue returned {moved.Count} messages after the move");
        var msg = moved[0];
        Ensure(msg.Body == Body, $"the moved body read back as '{msg.Body}'");
        var got = Typed(msg.MessageAttributes ?? []);
        var want = Typed(Attrs());
        Ensure(got.Count == want.Count && want.All(kv => got.TryGetValue(kv.Key, out var v) && v == kv.Value),
            $"the moved attributes read back as {{{string.Join(", ", got.Select(kv => $"'{kv.Key}': {kv.Value}"))}}}");
        Ensure(msg.MD5OfMessageAttributes == sent.MD5OfMessageAttributes,
            $"moved digest '{msg.MD5OfMessageAttributes}' differs from the send digest '{sent.MD5OfMessageAttributes}'");
        Ensure(msg.MD5OfBody == sent.MD5OfMessageBody, $"moved body digest '{msg.MD5OfBody}' differs from '{sent.MD5OfMessageBody}'");
        await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = srcUrl, ReceiptHandle = msg.ReceiptHandle });
        var left = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = dlqUrl, WaitTimeSeconds = 2 })).Messages ?? [];
        Ensure(left.Count == 0, $"the dead-letter queue still handed out {SqsFidelity.Repr(left.Select(m => m.Body))} after the move");
    }

    /// <summary><paramref name="want"/> seconds, cut to what the runner leaves this check, keeping room for teardown.</summary>
    private static double WaitS(FidelityContext ctx, double want) => Math.Max(1.0, Math.Min(want, ctx.TimeLeftSeconds - 45));

    private static Dictionary<string, (string DataType, string? StringValue, string? BinaryValue)> Typed(Dictionary<string, MessageAttributeValue> attrs) =>
        attrs.ToDictionary(kv => kv.Key, kv => (kv.Value.DataType, (string?)kv.Value.StringValue, kv.Value.BinaryValue is { } b ? Convert.ToHexString(b.ToArray()) : null));

    private static async Task<int> VisibleIn(AmazonSQSClient sqs, string url) =>
        int.Parse((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["ApproximateNumberOfMessages"] }))
            .Attributes["ApproximateNumberOfMessages"], System.Globalization.CultureInfo.InvariantCulture);

    private static async Task<List<ListMessageMoveTasksResultEntry>> Tasks(AmazonSQSClient sqs, string dlqArn) =>
        (await sqs.ListMessageMoveTasksAsync(new ListMessageMoveTasksRequest { SourceArn = dlqArn, MaxResults = 10 })).Results ?? [];

    /// <summary>Cancel a move task still running on <paramref name="dlqArn"/> and wait for it to stop.</summary>
    private static async Task SettleTasks(AmazonSQSClient sqs, string dlqArn, double budgetS)
    {
        var deadline = FidelityTime.StartNew();
        while (true)
        {
            var running = (await Tasks(sqs, dlqArn)).Where(t => t.Status is "RUNNING" or "CANCELLING").ToList();
            if (running.Count == 0)
            {
                return;
            }

            foreach (var task in running.Where(t => t.Status == "RUNNING"))
            {
                await sqs.CancelMessageMoveTaskAsync(new CancelMessageMoveTaskRequest { TaskHandle = task.TaskHandle });
            }

            if (deadline.Elapsed.TotalSeconds > budgetS)
            {
                throw Fail($"move tasks still running at teardown: {SqsFidelity.Repr(running.Select(t => t.TaskHandle))}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
