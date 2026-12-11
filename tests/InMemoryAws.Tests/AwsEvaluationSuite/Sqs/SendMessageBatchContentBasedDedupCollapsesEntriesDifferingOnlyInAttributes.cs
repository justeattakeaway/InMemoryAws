// Translated from behavioral/sqs/check_send_message_batch_content_based_dedup_collapses_entries_differing_only_in_attributes.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using System.Text.RegularExpressions;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.send-message-batch-content-based-dedup-collapses-entries-differing-only-in-attributes</summary>
[Category("AwsEvaluationSuite")]
public sealed partial class SendMessageBatchContentBasedDedupCollapsesEntriesDifferingOnlyInAttributes
{
    private const string Trace = "Root=1-67a2b3c4-0123456789abcdef01234567;Parent=0a1b2c3d4e5f6071;Sampled=0";

    [GeneratedRegex("^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$")]
    private static partial Regex Uuid();

    /// <summary>
    /// In one SendMessageBatch to a content-based FIFO queue, an entry repeating an earlier entry's
    /// body is a duplicate even though its message and system attributes differ; the first entry's
    /// attributes are what the queue delivers, and an entry with another body is kept.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/SQSDeveloperGuide/FIFO-queues-exactly-once-processing.html
    /// </summary>
    [Test]
    [DisplayName("sqs.send-message-batch-content-based-dedup-collapses-entries-differing-only-in-attributes")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-cbdbatch-") + ".fifo",
            Attributes = new() { ["FifoQueue"] = "true", ["ContentBasedDeduplication"] = "true" },
            Tags = new() { ["sim2real"] = "cbd-batch-attributes" },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(url), "AWS.SimpleQueueService.NonExistentQueue"));

        var token = Guid.NewGuid().ToString("N")[..10];
        var shared = $"payload-shared-{token}";
        var other = $"payload-other-{token}";
        var resp = await sqs.SendMessageBatchAsync(new SendMessageBatchRequest
        {
            QueueUrl = url,
            Entries =
            [
                new()
                {
                    Id = "first", MessageBody = shared, MessageGroupId = "lane",
                    MessageAttributes = new() { ["Origin"] = new() { DataType = "String", StringValue = "alpha" } },
                },
                new()
                {
                    Id = "repeat", MessageBody = shared, MessageGroupId = "lane",
                    MessageAttributes = new()
                    {
                        ["Origin"] = new() { DataType = "String", StringValue = "beta" },
                        ["Weight"] = new() { DataType = "Number", StringValue = "7" },
                    },
                    MessageSystemAttributes = new() { ["AWSTraceHeader"] = new() { DataType = "String", StringValue = Trace } },
                },
                new() { Id = "distinct", MessageBody = other, MessageGroupId = "lane" },
            ],
        });
        var failed = resp.Failed ?? [];
        Ensure(failed.Count == 0,
            $"every entry is valid, so none may fail; Failed was [{string.Join(", ", failed.Select(f => (f.Id, f.Code, f.Message)))}]");
        var ok = (resp.Successful ?? []).ToDictionary(e => e.Id);
        Ensure(ok.Keys.ToHashSet().SetEquals(["first", "repeat", "distinct"]),
            $"Successful must list all three entry ids, got [{string.Join(", ", ok.Keys.Order(StringComparer.Ordinal))}]");
        foreach (var (entryId, entry) in ok)
        {
            Ensure(Uuid().IsMatch(entry.MessageId), $"entry '{entryId}' MessageId is not UUID-shaped: '{entry.MessageId}'");
        }

        Ensure(ok["first"].MD5OfMessageAttributes != ok["repeat"].MD5OfMessageAttributes,
            "the two same-body entries must carry different attribute digests for the claim to hold");
        Ensure(ok["repeat"].MessageId == ok["first"].MessageId,
            "the same-body entry must be answered with the first entry's MessageId as a duplicate; " +
            "got two different ids");
        Ensure(ok["distinct"].MessageId != ok["first"].MessageId,
            "the entry with a different body must get its own MessageId");

        var msgs = await Drain(sqs, url, budgetS: 60);
        var bodies = msgs.Select(m => m.Body).ToList();
        Ensure(bodies.SequenceEqual([shared, other]),
            $"the queue must deliver the shared body once, then the other body; got [{string.Join(", ", bodies)}]");
        var head = msgs[0];
        var headAttrs = head.MessageAttributes ?? [];
        var origin = headAttrs.GetValueOrDefault("Origin")?.StringValue;
        Ensure(origin == "alpha", $"the delivered copy must keep the first entry's attributes, got '{origin}'");
        Ensure(!headAttrs.ContainsKey("Weight"),
            $"the duplicate's extra attribute leaked into the delivered copy: [{string.Join(", ", headAttrs.Keys)}]");
        Ensure(!(head.Attributes ?? []).ContainsKey("AWSTraceHeader"),
            "the duplicate's AWSTraceHeader must not appear on the first entry's delivered copy");
        Ensure(head.MessageId == ok["first"].MessageId,
            "the delivered shared-body message must be the one the first entry minted");
    }

    /// <summary>Receive and delete until three consecutive empty polls; returns every message seen.</summary>
    private static async Task<List<Message>> Drain(AmazonSQSClient sqs, string url, double budgetS)
    {
        List<Message> seen = [];
        var empty = 0;
        var deadline = FidelityTime.StartNew();
        while (empty < 3)
        {
            if (deadline.Elapsed.TotalSeconds > budgetS)
            {
                throw Fail($"queue did not drain within {budgetS}s; saw {seen.Count} message(s)");
            }

            var got = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 1,
                MessageAttributeNames = ["All"], MessageSystemAttributeNames = ["All"],
            })).Messages ?? [];
            empty = got.Count > 0 ? 0 : empty + 1;
            foreach (var m in got)
            {
                seen.Add(m);
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
            }
        }

        return seen;
    }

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
