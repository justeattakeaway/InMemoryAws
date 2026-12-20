// Translated from behavioral/sqs/check_send_message_batch_entry_with_a_disallowed_attribute_character_fails_alone_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.send-message-batch-entry-with-a-disallowed-attribute-character-fails-alone-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class SendMessageBatchEntryWithADisallowedAttributeCharacterFailsAloneRejected
{
    private const string Check = "send-message-batch-entry-with-a-disallowed-attribute-character-fails-alone-rejected";
    private const string Gone = "AWS.SimpleQueueService.NonExistentQueue";
    private const string Attr = "label";
    private const string Allowed = "#x9 | #xA | #xD | [#x20-#xD7FF] | [#xE000-#xFFFD] | [#x10000-#x10FFFF]";

    /// <summary>
    /// SendMessageBatch reports an entry whose String attribute value holds a code point outside
    /// the allowed set as a sender-fault failure of that entry alone; its siblings are enqueued with
    /// their attributes intact, and the refused entry never reaches the queue.
    /// </summary>
    [Test]
    [DisplayName("sqs.send-message-batch-entry-with-a-disallowed-attribute-character-fails-alone-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-batchattr-");
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = name, Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(SqsFidelity.Teardown(() => sqs.DeleteQueueAsync(url), Gone));
        var answer = await sqs.SendMessageBatchAsync(new SendMessageBatchRequest
        {
            QueueUrl = url,
            Entries = [Entry("first", "plain"), Entry("broken", "a\u0002b"), Entry("last", "tab\there")],
        });
        var okIds = (answer.Successful ?? []).Select(e => e.Id).Order(StringComparer.Ordinal).ToList();
        Ensure(okIds.SequenceEqual(["first", "last"]), $"successful entry ids were {SqsFidelity.Repr(okIds)}");
        var failed = (answer.Failed ?? []).Select(e => (e.Id, e.Code, e.SenderFault, e.Message)).ToList();
        (string, string, bool?, string)[] want =
        [
            ("broken", "InvalidParameterValue", true,
                $"Message (user) attribute '{Attr}' value contains invalid binary character '#x2'. " +
                $"You must use only the following supported characters: {Allowed}."),
        ];
        Ensure(failed.SequenceEqual(want), $"failed entries were [{string.Join(", ", failed)}], expected [{string.Join(", ", want)}]");
        var sentDigests = (answer.Successful ?? []).ToDictionary(e => $"body-{e.Id}", e => e.MD5OfMessageAttributes);

        var received = await SqsFidelity.Collect(sqs, url);
        var got = received
            .Select(m => (m.Body, string.Join(",", (m.MessageAttributes ?? []).Keys.Order(StringComparer.Ordinal)),
                m.MessageAttributes?.GetValueOrDefault(Attr)?.DataType, m.MessageAttributes?.GetValueOrDefault(Attr)?.StringValue))
            .OrderBy(t => t.Body, StringComparer.Ordinal)
            .ToList();
        (string, string, string?, string?)[] wantGot = [("body-first", Attr, "String", "plain"), ("body-last", Attr, "String", "tab\there")];
        Ensure(got.SequenceEqual(wantGot), $"the queue handed out [{string.Join(", ", got)}]; only the two accepted entries were enqueued");
        foreach (var msg in received)
        {
            var wantMd5 = sentDigests[msg.Body];
            Ensure(msg.MD5OfMessageAttributes == wantMd5,
                $"'{msg.Body}' came back with attribute digest '{msg.MD5OfMessageAttributes}', but its Successful entry reported '{wantMd5}'");
        }
    }

    private static SendMessageBatchRequestEntry Entry(string id, string value) => new()
    {
        Id = id, MessageBody = $"body-{id}",
        MessageAttributes = new() { [Attr] = new() { DataType = "String", StringValue = value } },
    };
}
