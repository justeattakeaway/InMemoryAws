// Translated from behavioral/sqs/check_send_message_batch_every_entry_invalid_answers_with_all_failed_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.send-message-batch-every-entry-invalid-answers-with-all-failed-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class SendMessageBatchEveryEntryInvalidAnswersWithAllFailedRejected
{
    private const string Check = "send-message-batch-every-entry-invalid-answers-with-all-failed-rejected";
    private const string Allowed = "#x9 | #xA | #xD | [#x20-#xD7FF] | [#xE000-#xFFFD] | [#x10000-#x10FFFF]";

    /// <summary>
    /// A SendMessageBatch whose every entry is invalid still answers, Successful empty and each entry
    /// in Failed under its own Id with its own cause, and enqueues nothing; the entries' legal
    /// neighbours then enqueue exactly themselves.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/APIReference/API_SendMessageBatch.html
    /// </summary>
    [Test]
    [DisplayName("sqs.send-message-batch-every-entry-invalid-answers-with-all-failed-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-smball-");
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = name, Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));

        var resp = await sqs.SendMessageBatchAsync(new SendMessageBatchRequest
        {
            QueueUrl = url,
            Entries =
            [
                new() { Id = "blank", MessageBody = "" },
                new() { Id = "too-late", MessageBody = "refused-delayed", DelaySeconds = 901 },
                new() { Id = "ctrl-char", MessageBody = "refused-\x07-bell" },
            ],
        });

        // AWS leaves Successful out of the answer when no entry succeeded.
        Ensure(resp.Successful is null or { Count: 0 },
            $"invalid entries were accepted: [{string.Join(", ", (resp.Successful ?? []).Select(s => s.Id))}]");
        var failed = resp.Failed ?? [];
        var rows = failed.ToDictionary(f => f.Id, f => (f.Code, f.Message, f.SenderFault));
        var want = new Dictionary<string, (string, string, bool?)>
        {
            ["blank"] = ("EmptyValue", "No Value Found for SendMessageBatchRequestEntry.1.MessageBody.", true),
            ["too-late"] = (
                "InvalidParameterValue",
                "Value 901 for parameter DelaySeconds is invalid. Reason: DelaySeconds must be >= 0 " +
                "and <= 900.",
                true),
            ["ctrl-char"] = (
                "InvalidMessageContents",
                "Invalid binary character '#x7' was found in the message body, the set of allowed " +
                $"characters is {Allowed}.",
                true),
        };
        Ensure(failed.Count == 3, $"Failed has {failed.Count} rows for 3 entries");
        foreach (var (eid, row) in want)
        {
            var got = rows.TryGetValue(eid, out var r) ? r : default;
            Ensure(got == row, $"entry '{eid}': Failed row {got}, expected {row}");
        }

        var control = await sqs.SendMessageBatchAsync(new SendMessageBatchRequest
        {
            QueueUrl = url,
            Entries =
            [
                new() { Id = "blank", MessageBody = " " },
                new() { Id = "too-late", MessageBody = "accepted-delayed", DelaySeconds = 900 },
                new() { Id = "ctrl-char", MessageBody = "accepted-\t-tab" },
            ],
        });
        Ensure(control.Failed is null or { Count: 0 },
            $"the legal neighbours were refused: [{string.Join(", ", (control.Failed ?? []).Select(f => (f.Id, f.Code, f.Message)))}]");
        Ensure((control.Successful ?? []).Select(s => s.Id).Order(StringComparer.Ordinal).SequenceEqual(["blank", "ctrl-char", "too-late"]),
            $"neighbour Successful Ids: [{string.Join(", ", (control.Successful ?? []).Select(s => s.Id))}]");

        // Only the two undelayed neighbours can be received; no refused body ever appears.
        var bodies = new List<string>();
        var deadline = FidelityTime.StartNew();
        var budget = BudgetSeconds(ctx, 60.0, 30);
        while (bodies.Count < 2)
        {
            if (deadline.Elapsed.TotalSeconds > budget)
            {
                throw Fail($"received only [{string.Join(", ", bodies)}] of the two undelayed neighbours");
            }

            foreach (var m in (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2 })).Messages ?? [])
            {
                bodies.Add(m.Body);
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
            }
        }

        Ensure(bodies.Order(StringComparer.Ordinal).SequenceEqual([" ", "accepted-\t-tab"]), $"received bodies [{string.Join(", ", bodies)}]");

        // Exactly one message is delayed: the 900 s neighbour, not the refused 901 s entry as well.
        deadline = FidelityTime.StartNew();
        budget = BudgetSeconds(ctx, 60.0, 20);
        while (true)
        {
            var counts = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest
            {
                QueueUrl = url, AttributeNames = ["ApproximateNumberOfMessages", "ApproximateNumberOfMessagesDelayed"],
            })).Attributes!;
            if (counts.Count == 2 && counts["ApproximateNumberOfMessages"] == "0" && counts["ApproximateNumberOfMessagesDelayed"] == "1")
            {
                break;
            }

            if (deadline.Elapsed.TotalSeconds > budget)
            {
                throw Fail($"expected 0 visible and 1 delayed message, the queue reports {{{string.Join(", ", counts)}}}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>A wait bounded by cap_s and by the runner's remaining time less reserve_s, at least 1 s.</summary>
    private static double BudgetSeconds(FidelityContext ctx, double capSeconds, double reserveSeconds = 0.0) =>
        Math.Max(1.0, Math.Min(capSeconds, ctx.TimeLeftSeconds - reserveSeconds));
}
