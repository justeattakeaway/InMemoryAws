// Translated from behavioral/sqs/check_send_message_batch_entry_with_an_invalid_attribute_character_fails_alone_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.send-message-batch-entry-with-an-invalid-attribute-character-fails-alone-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class SendMessageBatchEntryWithAnInvalidAttributeCharacterFailsAloneRejected
{
    private const string Check = "send-message-batch-entry-with-an-invalid-attribute-character-fails-alone-rejected";
    private const string Gone = "AWS.SimpleQueueService.NonExistentQueue";
    private const string Permitted = "#x9 | #xA | #xD | [#x20-#xD7FF] | [#xE000-#xFFFD] | [#x10000-#x10FFFF]";

    /// <summary>
    /// In SendMessageBatch an entry whose String attribute holds a code point outside the XML
    /// character set fails alone as a sender fault naming the attribute and character, and only its
    /// siblings, whose values use the set's edge characters, are enqueued with those values intact.
    /// </summary>
    [Test]
    [DisplayName("sqs.send-message-batch-entry-with-an-invalid-attribute-character-fails-alone-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-batchattr-"), Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(SqsFidelity.Teardown(() => sqs.DeleteQueueAsync(url), Gone));
        var kept = new Dictionary<string, string> { ["first"] = "low \u0020 tab\t", ["last"] = "high \ufffd\U00010000" };
        var resp = await sqs.SendMessageBatchAsync(new SendMessageBatchRequest
        {
            QueueUrl = url,
            Entries = [Entry("first", kept["first"]), Entry("broken", "nul\u0000here"), Entry("last", kept["last"])],
        });
        var okIds = (resp.Successful ?? []).Select(e => e.Id).Order(StringComparer.Ordinal).ToList();
        Ensure(okIds.SequenceEqual(["first", "last"]), $"the valid entries should succeed; succeeded {SqsFidelity.Repr(okIds)}");
        var failed = (resp.Failed ?? []).Select(f => (f.Id, f.SenderFault, f.Code, f.Message)).ToList();
        (string, bool?, string, string)[] want =
        [
            ("broken", true, "InvalidParameterValue",
                "Message (user) attribute 'note' value contains invalid binary character '#x0'. You " +
                $"must use only the following supported characters: {Permitted}."),
        ];
        Ensure(failed.SequenceEqual(want), $"expected the one failed entry [{string.Join(", ", want)}], got [{string.Join(", ", failed)}]");

        var delivered = await SqsFidelity.Drain(sqs, url, 2, attributeNames: ["All"]);
        var seen = new Dictionary<string, string?>();
        foreach (var m in delivered)
        {
            seen[m.Body] = m.MessageAttributes?.GetValueOrDefault("note")?.StringValue;
        }

        Ensure(seen.Count == 2 && seen.GetValueOrDefault("batch-first") == kept["first"] && seen.GetValueOrDefault("batch-last") == kept["last"],
            $"the queue should hold exactly the two valid entries with their values; got {{{string.Join(", ", seen.Select(kv => $"'{kv.Key}': '{kv.Value}'"))}}}");
        Ensure(delivered.Count == 2, $"expected two deliveries, got {delivered.Count}");
    }

    private static SendMessageBatchRequestEntry Entry(string ident, string value) => new()
    {
        Id = ident, MessageBody = $"batch-{ident}",
        MessageAttributes = new() { ["note"] = new() { DataType = "String", StringValue = value } },
    };
}
