// Translated from behavioral/sqs/check_send_message_list_valued_attribute_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SqsQueueProbes;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.send-message-list-valued-attribute-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class SendMessageListValuedAttributeRejected
{
    private const string Check = "send-message-list-valued-attribute-rejected";
    private const string Code = "AWS.SimpleQueueService.UnsupportedOperation";
    private const string SendMessage = "Message attribute list values in SendMessage operation are not supported.";
    private const string BatchMessage = "Message attribute list values in SendMessageBatch operation are not supported.";

    /// <summary>
    /// A message attribute carrying StringListValues or BinaryListValues is refused as unsupported,
    /// alone or beside a scalar value, and in a batch the whole request is refused; only the scalar
    /// forms are accepted and enqueued.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/APIReference/API_MessageAttributeValue.html
    /// </summary>
    [Test]
    [DisplayName("sqs.send-message-list-valued-attribute-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-listattr-");
        var url = await Create(ctx, sqs, name, Check, new() { ["VisibilityTimeout"] = "60" });
        Ensure(url.TrimEnd('/').EndsWith($"/{ctx.Account}/{name}", StringComparison.Ordinal), $"queue URL has an unexpected form: '{url}'");

        var runId = Guid.NewGuid().ToString("N")[..8];
        var refused = new Dictionary<string, SqsAttributeDict>
        {
            ["string-list"] = new("String", StringListValues: ["red", "blue"]),
            ["string-list-beside-scalar"] = new("String", "red", StringListValues: ["blue"]),
            ["binary-list"] = new("Binary", BinaryListValues: [[0x01, 0x02]]),
            ["binary-list-beside-scalar"] = new("Binary", BinaryValue: [0x01], BinaryListValues: [[0x02]]),
        };
        foreach (var (label, attr) in refused)
        {
            var got = await SqsFidelity.Refusal(() => Send($"{label}-{runId}", attr), $"SendMessage with a {label} attribute was expected to be refused but succeeded");
            Ensure(got == (Code, SendMessage), $"SendMessage with a {label} attribute answered {got}, expected {(Code, SendMessage)}");
        }

        var batchGot = await SqsFidelity.Refusal(() => sqs.SendMessageBatchAsync(new SendMessageBatchRequest
        {
            QueueUrl = url,
            Entries =
            [
                new() { Id = "plain", MessageBody = $"batch-plain-{runId}" },
                new()
                {
                    Id = "listed", MessageBody = $"batch-listed-{runId}",
                    MessageAttributes = new() { ["colour"] = refused["string-list"].ToMessageAttribute() },
                },
            ],
        }));
        Ensure(batchGot == (Code, BatchMessage),
            $"SendMessageBatch with one list-valued entry answered {batchGot}, expected {(Code, BatchMessage)}");

        // The legal neighbours: each attribute with its scalar value alone.
        var accepted = new Dictionary<string, SqsAttributeDict>
        {
            [$"string-scalar-{runId}"] = new("String", "red"),
            [$"binary-scalar-{runId}"] = new("Binary", BinaryValue: [0x01, 0x02]),
        };
        foreach (var (body, attr) in accepted)
        {
            var sent = await Send(body, attr);
            Ensure(!string.IsNullOrEmpty(sent.MessageId), $"SendMessage of '{body}' returned no MessageId");
        }

        var okBatch = await sqs.SendMessageBatchAsync(new SendMessageBatchRequest
        {
            QueueUrl = url, Entries = [new() { Id = "plain", MessageBody = $"batch-resent-{runId}" }],
        });
        Ensure((okBatch.Successful ?? []).Select(e => e.Id).SequenceEqual(["plain"]) && (okBatch.Failed ?? []).Count == 0,
            $"the batch without the list-valued entry must succeed whole: Failed {SqsFidelity.Repr((okBatch.Failed ?? []).Select(f => f.Message))}");

        HashSet<string> want = [.. accepted.Keys, $"batch-resent-{runId}"];
        HashSet<string> seen = [];
        await DrainToZero(sqs, url, want, seen, m => seen.Add(m.Body), Budget(ctx, 20.0, 120.0, 60));
        Ensure(seen.SetEquals(want),
            $"the queue held {Sorted(seen)}; only the accepted messages {Sorted(want)} may be enqueued");

        Task<SendMessageResponse> Send(string body, SqsAttributeDict attr) => sqs.SendMessageAsync(new SendMessageRequest
        {
            QueueUrl = url, MessageBody = body, MessageAttributes = new() { ["colour"] = attr.ToMessageAttribute() },
        });
    }
}
