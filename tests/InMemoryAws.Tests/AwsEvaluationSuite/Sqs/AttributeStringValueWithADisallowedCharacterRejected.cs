// Translated from behavioral/sqs/check_attribute_string_value_with_a_disallowed_character_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.attribute-string-value-with-a-disallowed-character-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class AttributeStringValueWithADisallowedCharacterRejected
{
    private const string Check = "attribute-string-value-with-a-disallowed-character-rejected";

    // U+0008 lies outside the XML 1.0 character set; tab and U+FFFD are its legal neighbours.
    private const string Bad = "line\u0008feed";
    private const string GoodTab = "col1\tcol2";
    private const string GoodEdge = "edge\uFFFDend";
    private const string WantCode = "InvalidParameterValue";
    private const string WantMsg =
        "Message (user) attribute 'note' value contains invalid binary character '#x8'. You must use " +
        "only the following supported characters: #x9 | #xA | #xD | [#x20-#xD7FF] | [#xE000-#xFFFD] " +
        "| [#x10000-#x10FFFF].";

    /// <summary>
    /// A String message attribute whose value holds a character outside the allowed set is refused
    /// on SendMessage and fails only its own SendMessageBatch entry; nothing of it is enqueued, while
    /// tab and U+FFFD values, and the same bytes as a Binary value, are delivered byte-exact.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/APIReference/API_MessageAttributeValue.html
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/SQSDeveloperGuide/quotas-messages.html
    /// </summary>
    [Test]
    [DisplayName("sqs.attribute-string-value-with-a-disallowed-character-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-behav-attrchar-");
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = name, Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));

        var ok = await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = "single-good", MessageAttributes = Attr(GoodTab) });
        Ensure(!string.IsNullOrEmpty(ok.MessageId), $"positive control: the tab-valued attribute send gave {ok}");

        var err = await SqsFidelity.Refusal(() => sqs.SendMessageAsync(new SendMessageRequest
        {
            QueueUrl = url, MessageBody = "single-bad", MessageAttributes = Attr(Bad),
        }));
        Ensure(err == (WantCode, WantMsg), $"SendMessage with U+0008 in an attribute value gave {err}");

        var batch = await sqs.SendMessageBatchAsync(new SendMessageBatchRequest
        {
            QueueUrl = url,
            Entries =
            [
                new() { Id = "good", MessageBody = "batch-good", MessageAttributes = Attr(GoodEdge) },
                new() { Id = "bad", MessageBody = "batch-bad", MessageAttributes = Attr(Bad) },
            ],
        });
        var succeeded = (batch.Successful ?? []).Select(e => e.Id).ToList();
        var failed = (batch.Failed ?? []).ToDictionary(e => e.Id);
        Ensure(succeeded.SequenceEqual(["good"]), $"batch Successful ids were {SqsFidelity.Repr(succeeded)}, expected ['good']");
        Ensure(failed.Keys.SequenceEqual(["bad"]), $"batch Failed ids were {SqsFidelity.Repr(failed.Keys)}, expected ['bad']");
        var entry = failed["bad"];
        Ensure(entry.Code == WantCode && entry.Message == WantMsg && entry.SenderFault == true,
            $"the refused batch entry read ({entry.Code}, {entry.Message}, {entry.SenderFault})");

        // The same byte is legal in a Binary attribute, which carries no character set.
        var raw = Encoding.UTF8.GetBytes(Bad);
        await sqs.SendMessageAsync(new SendMessageRequest
        {
            QueueUrl = url, MessageBody = "binary-good",
            MessageAttributes = new() { ["note"] = new() { DataType = "Binary", BinaryValue = new MemoryStream(raw) } },
        });

        var got = await Drain(sqs, url, 3);
        var delivered = got
            .Select(m =>
            {
                var note = m.MessageAttributes?.GetValueOrDefault("note");
                return (Body: m.Body, Str: note?.StringValue, Bin: note?.BinaryValue is { } b ? Convert.ToHexString(b.ToArray()) : null);
            })
            .OrderBy(t => t.Body, StringComparer.Ordinal)
            .ToList();
        (string, string?, string?)[] expected =
        [
            ("batch-good", GoodEdge, null), ("binary-good", null, Convert.ToHexString(raw)), ("single-good", GoodTab, null),
        ];
        Ensure(delivered.SequenceEqual(expected),
            "the queue must hold exactly the three accepted messages with their values byte-exact; " +
            $"received [{string.Join(", ", delivered)}]");
    }

    private static Dictionary<string, MessageAttributeValue> Attr(string value) =>
        new() { ["note"] = new() { DataType = "String", StringValue = value } };

    /// <summary>Receive and delete until <paramref name="want"/> messages arrived and one more receive comes back empty.</summary>
    private static async Task<List<Message>> Drain(AmazonSQSClient sqs, string url, int want)
    {
        List<Message> got = [];
        var deadline = FidelityTime.StartNew();
        while (deadline.Elapsed < TimeSpan.FromSeconds(40))
        {
            var msgs = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2, MessageAttributeNames = ["All"],
            })).Messages ?? [];
            if (msgs.Count == 0 && got.Count >= want)
            {
                return got;
            }

            foreach (var m in msgs)
            {
                got.Add(m);
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
            }
        }

        throw Fail($"drained {got.Count} message(s) of {want} before the deadline");
    }
}
