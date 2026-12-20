// Translated from behavioral/sqs/check_string_attribute_value_outside_the_xml_character_set_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.string-attribute-value-outside-the-xml-character-set-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class StringAttributeValueOutsideTheXmlCharacterSetRejected
{
    private const string Check = "string-attribute-value-outside-the-xml-character-set-rejected";
    private const string Gone = "AWS.SimpleQueueService.NonExistentQueue";
    private const string Permitted = "#x9 | #xA | #xD | [#x20-#xD7FF] | [#xE000-#xFFFD] | [#x10000-#x10FFFF]";

    // Each refused code point beside the label SQS prints for it.
    private static readonly (string Ch, string Shown)[] Outside =
        [("\u0000", "#x0"), ("\u0008", "#x8"), ("\u001f", "#x1F"), ("\ufffe", "#xFFFE")];

    // The legal neighbours of those code points, carried in one String value.
    private const string Edges = "edge:\t\n\r \ud7ff\ue000\ufffd\U00010000\U0010ffff";
    private static readonly byte[] Raw = [0x00, 0x08, 0x1f, 0xff, 0xfe];

    /// <summary>
    /// A String message attribute value holding a code point outside the XML character set is
    /// refused with InvalidParameterValue naming the attribute and the character, and nothing is
    /// enqueued; the set's edge characters in a String, and the same bytes as Binary, are delivered.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/SQSDeveloperGuide/sqs-message-metadata.html
    /// </summary>
    [Test]
    [DisplayName("sqs.string-attribute-value-outside-the-xml-character-set-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-attrchars-"), Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(SqsFidelity.Teardown(() => sqs.DeleteQueueAsync(url), Gone));
        await sqs.SendMessageAsync(new SendMessageRequest
        {
            QueueUrl = url, MessageBody = "legal-neighbours",
            MessageAttributes = new()
            {
                ["label"] = new() { DataType = "String", StringValue = Edges },
                ["blob"] = new() { DataType = "Binary", BinaryValue = new MemoryStream(Raw) },
            },
        });
        foreach (var (ch, shown) in Outside)
        {
            var err = await SqsFidelity.Error(() => sqs.SendMessageAsync(new SendMessageRequest
            {
                QueueUrl = url, MessageBody = $"refused-{shown}",
                MessageAttributes = new() { ["label"] = new() { DataType = "String", StringValue = $"a{ch}b" } },
            }));
            var want =
                "Message (user) attribute 'label' value contains invalid binary character " +
                $"'{shown}'. You must use only the following supported characters: {Permitted}.";
            var got = (err.Code, err.Message);
            Ensure(got == ("InvalidParameterValue", want),
                $"a String value holding {shown}: expected ('InvalidParameterValue', '{want}'), got {got}");
        }

        var delivered = await SqsFidelity.Drain(sqs, url, 1, attributeNames: ["All"]);
        var bodies = delivered.Select(m => m.Body).ToList();
        Ensure(bodies.SequenceEqual(["legal-neighbours"]), $"only the legal-neighbour message belongs in the queue; received bodies {SqsFidelity.Repr(bodies)}");
        var attrs = delivered[0].MessageAttributes ?? [];
        Ensure(attrs.GetValueOrDefault("label")?.StringValue == Edges,
            $"the edge characters did not round-trip exactly: {attrs.GetValueOrDefault("label")?.StringValue}");
        var blob = attrs.GetValueOrDefault("blob")?.BinaryValue?.ToArray();
        Ensure(blob is not null && blob.AsSpan().SequenceEqual(Raw),
            $"the Binary value with the same code points did not round-trip: {(blob is null ? "None" : Convert.ToHexString(blob))}");
    }
}
