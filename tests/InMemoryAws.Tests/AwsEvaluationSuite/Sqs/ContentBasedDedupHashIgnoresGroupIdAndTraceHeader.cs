// Translated from behavioral/sqs/check_content_based_dedup_hash_ignores_group_id_and_trace_header.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using System.Security.Cryptography;
using System.Text;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.content-based-dedup-hash-ignores-group-id-and-trace-header</summary>
[Category("AwsEvaluationSuite")]
public sealed class ContentBasedDedupHashIgnoresGroupIdAndTraceHeader
{
    private const string Check = "content-based-dedup-hash-ignores-group-id-and-trace-header";
    private const string Gone = "AWS.SimpleQueueService.NonExistentQueue";

    /// <summary>
    /// Content-based FIFO dedup hashes the body alone: the same body resent under another message
    /// group and another AWSTraceHeader is swallowed, and the first send's group and header survive.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/SQSDeveloperGuide/FIFO-queues-exactly-once-processing.html
    /// </summary>
    [Test]
    [DisplayName("sqs.content-based-dedup-hash-ignores-group-id-and-trace-header")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-cbd-grp-") + ".fifo";
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = name,
            Attributes = new() { ["FifoQueue"] = "true", ["ContentBasedDeduplication"] = "true" },
            Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(url), Gone));

        var body = $"order placed {name}";
        var otherBody = $"order shipped {name}";
        var headerA = TraceHeader(name + "/a");
        var headerB = TraceHeader(name + "/b");

        var first = await sqs.SendMessageAsync(new SendMessageRequest
        {
            QueueUrl = url, MessageBody = body, MessageGroupId = "alpha",
            MessageSystemAttributes = new() { ["AWSTraceHeader"] = new() { DataType = "String", StringValue = headerA } },
        });
        var repeat = await sqs.SendMessageAsync(new SendMessageRequest
        {
            QueueUrl = url, MessageBody = body, MessageGroupId = "beta",
            MessageSystemAttributes = new() { ["AWSTraceHeader"] = new() { DataType = "String", StringValue = headerB } },
        });
        Ensure(repeat.MessageId == first.MessageId,
            $"same body in another group got MessageId '{repeat.MessageId}', expected the first send's '{first.MessageId}'");
        Ensure(repeat.SequenceNumber == first.SequenceNumber,
            $"deduplicated send answered SequenceNumber '{repeat.SequenceNumber}', expected '{first.SequenceNumber}'");

        var control = await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = otherBody, MessageGroupId = "beta" });
        Ensure(control.MessageId != first.MessageId,
            "a different body in group beta was deduplicated against the first message");

        var got = await Drain(sqs, url, 2);
        var byBody = new Dictionary<string, Message>();
        foreach (var m in got)
        {
            byBody[m.Body] = m;
        }

        Ensure(got.Select(m => m.Body).Order(StringComparer.Ordinal).SequenceEqual(new[] { body, otherBody }.Order(StringComparer.Ordinal)),
            $"received bodies [{string.Join(", ", got.Select(m => m.Body))}], expected exactly one of each of [{body}, {otherBody}]");
        var kept = byBody[body];
        Ensure(kept.MessageId == first.MessageId,
            $"delivered copy has MessageId '{kept.MessageId}', expected '{first.MessageId}'");
        var keptAttrs = kept.Attributes ?? [];
        Ensure(keptAttrs.GetValueOrDefault("MessageGroupId") == "alpha",
            $"delivered copy is in group '{keptAttrs.GetValueOrDefault("MessageGroupId")}', expected 'alpha'");
        Ensure(keptAttrs.GetValueOrDefault("AWSTraceHeader") == headerA,
            $"delivered copy carries trace header '{keptAttrs.GetValueOrDefault("AWSTraceHeader")}', expected the first send's '{headerA}'");
        var expectedId = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(body)));
        Ensure(keptAttrs.GetValueOrDefault("MessageDeduplicationId") == expectedId,
            $"delivered MessageDeduplicationId '{keptAttrs.GetValueOrDefault("MessageDeduplicationId")}', expected the body's SHA-256 '{expectedId}'");
        var otherGroup = (byBody[otherBody].Attributes ?? []).GetValueOrDefault("MessageGroupId");
        Ensure(otherGroup == "beta", $"control message landed in group '{otherGroup}', expected 'beta'");

        var leftover = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 5 })).Messages ?? [];
        Ensure(leftover.Count == 0,
            $"a long poll after the drain returned [{string.Join(", ", leftover.Select(m => m.Body))}]; the beta duplicate must never be delivered");
    }

    /// <summary>A well-formed X-Ray trace header whose ids derive from <paramref name="seed"/>.</summary>
    private static string TraceHeader(string seed)
    {
        var digest = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(seed)));
        return $"Root=1-{digest[..8]}-{digest[8..32]};Parent={digest[32..48]};Sampled=1";
    }

    /// <summary>Receive and delete until <paramref name="want"/> messages arrived or the budget runs out.</summary>
    private static async Task<List<Message>> Drain(AmazonSQSClient sqs, string url, int want, double budgetS = 60.0)
    {
        List<Message> got = [];
        var deadline = FidelityTime.StartNew();
        while (got.Count < want && deadline.Elapsed.TotalSeconds < budgetS)
        {
            var batch = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2, MessageSystemAttributeNames = ["All"],
            })).Messages ?? [];
            foreach (var msg in batch)
            {
                got.Add(msg);
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = msg.ReceiptHandle });
            }
        }

        return got;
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
