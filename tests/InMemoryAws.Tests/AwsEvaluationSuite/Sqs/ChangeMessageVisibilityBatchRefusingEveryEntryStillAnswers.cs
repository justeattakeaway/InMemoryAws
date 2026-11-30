// Translated from behavioral/sqs/check_change_message_visibility_batch_refusing_every_entry_still_answers.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.change-message-visibility-batch-refusing-every-entry-still-answers</summary>
[Category("AwsEvaluationSuite")]
public sealed class ChangeMessageVisibilityBatchRefusingEveryEntryStillAnswers
{
    private const string Check = "change-message-visibility-batch-refusing-every-entry-still-answers";
    private const int HoldS = 600;
    private const string RangeReason = "VisibilityTimeout must be an integer between 0 and 43200.";
    private const string BadHandleText = "The input receipt handle is invalid.";

    /// <summary>
    /// A visibility batch whose every entry is invalid still answers: Successful is empty, Failed
    /// names each entry with its own code and reason, and every in-flight message stays hidden.
    /// </summary>
    [Test]
    [DisplayName("sqs.change-message-visibility-batch-refusing-every-entry-still-answers")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var unique = FidelityContext.UniqueName("sim2real-cmvb-allfail-");
        var name = unique[..Math.Min(70, unique.Length)] + ".fifo";
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = name,
            Attributes = new() { ["FifoQueue"] = "true", ["ContentBasedDeduplication"] = "true" },
            Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));

        // Two message groups, so a FIFO receive can hand out both messages at once.
        await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = "lower-edge", MessageGroupId = "ga" });
        await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = "upper-edge", MessageGroupId = "gb" });
        var held = await Collect(sqs, url, 2, HoldS);
        var lower = held["lower-edge"].ReceiptHandle;
        var upper = held["upper-edge"].ReceiptHandle;

        var refused = await sqs.ChangeMessageVisibilityBatchAsync(new ChangeMessageVisibilityBatchRequest
        {
            QueueUrl = url,
            Entries =
            [
                new() { Id = "below", ReceiptHandle = lower, VisibilityTimeout = -1 },
                new() { Id = "above", ReceiptHandle = upper, VisibilityTimeout = 43201 },
                new() { Id = "forged", ReceiptHandle = "not-a-receipt-handle", VisibilityTimeout = 0 },
            ],
        });
        var status = (int)refused.HttpStatusCode;
        Ensure(status == 200, $"a batch refusing every entry answered HTTP {status}, expected 200");
        Ensure(refused.Successful is null or { Count: 0 },
            $"Successful was [{string.Join(", ", (refused.Successful ?? []).Select(s => s.Id))}], expected no accepted entry");
        var failedRows = refused.Failed ?? [];
        var failed = failedRows.ToDictionary(e => e.Id, e => (e.Code, e.SenderFault, e.Message));
        Ensure(failedRows.Count == 3, $"Failed held {failedRows.Count} entries, expected one per request entry");
        var expected = new Dictionary<string, (string, bool?, string)>
        {
            ["below"] = ("InvalidParameterValue", true, $"Value -1 for parameter VisibilityTimeout is invalid. Reason: {RangeReason}"),
            ["above"] = ("InvalidParameterValue", true, $"Value 43201 for parameter VisibilityTimeout is invalid. Reason: {RangeReason}"),
            ["forged"] = ("ReceiptHandleIsInvalid", true, BadHandleText),
        };
        Ensure(failed.Count == expected.Count && expected.All(kv => failed.TryGetValue(kv.Key, out var row) && row == kv.Value),
            $"Failed entries were [{string.Join(", ", failed)}], expected [{string.Join(", ", expected)}]");

        // FIFO never redelivers an in-flight message, so an empty receive means no entry applied.
        var leaked = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 5 })).Messages ?? [];
        Ensure(leaked.Count == 0,
            $"after the refused batch the queue handed out [{string.Join(", ", leaked.Select(m => m.Body))}]; " +
            "no refused entry may change a message's visibility");
        // The approximate counters converge shortly after a receive; poll until they settle.
        var deadline = FidelityTime.StartNew();
        (string, string) counts;
        while (true)
        {
            counts = await Counts(sqs, url);
            if (counts == ("0", "2") || deadline.Elapsed.TotalSeconds >= 30)
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        Ensure(counts == ("0", "2"), $"(visible, in flight) was {counts} after the refused batch, expected ('0', '2')");

        // Legal neighbour: the same two handles at VisibilityTimeout 0 are both accepted.
        var released = await sqs.ChangeMessageVisibilityBatchAsync(new ChangeMessageVisibilityBatchRequest
        {
            QueueUrl = url,
            Entries =
            [
                new() { Id = "below", ReceiptHandle = lower, VisibilityTimeout = 0 },
                new() { Id = "above", ReceiptHandle = upper, VisibilityTimeout = 0 },
            ],
        });
        var ok = (released.Successful ?? []).Select(e => e.Id).Order(StringComparer.Ordinal).ToList();
        Ensure(ok.SequenceEqual(["above", "below"]), $"release batch Successful ids [{string.Join(", ", ok)}], expected both");
        Ensure(released.Failed is null or { Count: 0 }, $"release batch Failed [{string.Join(", ", (released.Failed ?? []).Select(f => f.Id))}]");

        var again = await Collect(sqs, url, 2, 30);
        var receives = again.ToDictionary(kv => kv.Key, kv => kv.Value.Attributes!["ApproximateReceiveCount"]);
        Ensure(receives.Count == 2 && receives.GetValueOrDefault("lower-edge") == "2" && receives.GetValueOrDefault("upper-edge") == "2",
            $"receive counts after release were [{string.Join(", ", receives)}]; each message is on its second receive");
    }

    /// <summary>Receive until ``want`` distinct bodies arrive; body -> message, each held ``hold_s``.</summary>
    private static async Task<Dictionary<string, Message>> Collect(AmazonSQSClient sqs, string url, int want, int holdS)
    {
        var found = new Dictionary<string, Message>();
        var deadline = FidelityTime.StartNew();
        while (found.Count < want && deadline.Elapsed.TotalSeconds < 60)
        {
            var page = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2,
                VisibilityTimeout = holdS, MessageSystemAttributeNames = ["ApproximateReceiveCount"],
            })).Messages ?? [];
            foreach (var msg in page)
            {
                found.TryAdd(msg.Body, msg);
            }
        }

        Ensure(found.Count == want, $"received bodies [{string.Join(", ", found.Keys.Order(StringComparer.Ordinal))}], expected {want} distinct ones");
        return found;
    }

    private static async Task<(string, string)> Counts(AmazonSQSClient sqs, string url)
    {
        var attrs = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest
        {
            QueueUrl = url,
            AttributeNames = ["ApproximateNumberOfMessages", "ApproximateNumberOfMessagesNotVisible"],
        })).Attributes!;
        return (attrs["ApproximateNumberOfMessages"], attrs["ApproximateNumberOfMessagesNotVisible"]);
    }
}
