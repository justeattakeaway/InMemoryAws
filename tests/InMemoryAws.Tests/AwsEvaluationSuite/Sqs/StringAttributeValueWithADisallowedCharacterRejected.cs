// Translated from behavioral/sqs/check_string_attribute_value_with_a_disallowed_character_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.string-attribute-value-with-a-disallowed-character-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class StringAttributeValueWithADisallowedCharacterRejected
{
    private const string Check = "string-attribute-value-with-a-disallowed-character-rejected";
    private const string Gone = "AWS.SimpleQueueService.NonExistentQueue";
    private const string Attr = "note";
    private const string Allowed = "#x9 | #xA | #xD | [#x20-#xD7FF] | [#xE000-#xFFFD] | [#x10000-#x10FFFF]";

    // Code points outside the XML character set the message-content rule admits.
    private static readonly (string Char, string Label)[] Disallowed = [("\u0001", "#x1"), ("\ufffe", "#xFFFE")];

    // Legal neighbours at the edges of that set, each in its own String attribute.
    private static readonly Dictionary<string, string> Legal = new()
    {
        ["whitespace"] = "a\tb\nc\rd",
        ["bmp-edges"] = " \ud7ff\ue000\ufffd",
        ["astral"] = "\U00010000\U0010ffff",
    };

    /// <summary>
    /// A String message attribute value carrying a code point outside the allowed XML set is
    /// refused, and nothing is enqueued; edge characters inside the set round-trip byte-exact with
    /// a matching attribute digest.
    /// </summary>
    [Test]
    [DisplayName("sqs.string-attribute-value-with-a-disallowed-character-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-attrval-");
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = name, Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(SqsFidelity.Teardown(() => sqs.DeleteQueueAsync(url), Gone));
        foreach (var (c, label) in Disallowed)
        {
            var got = await SqsFidelity.Refusal(() => sqs.SendMessageAsync(new SendMessageRequest
            {
                QueueUrl = url, MessageBody = $"refused-{label}",
                MessageAttributes = new() { [Attr] = new() { DataType = "String", StringValue = $"x{c}y" } },
            }));
            var want = ("InvalidParameterValue",
                $"Message (user) attribute '{Attr}' value contains invalid binary character " +
                $"'{label}'. You must use only the following supported characters: {Allowed}.");
            Ensure(got == want, $"a String attribute value holding {label} gave {got}, expected {want}");
        }

        var attrs = Legal.ToDictionary(kv => kv.Key, kv => new MessageAttributeValue { DataType = "String", StringValue = kv.Value });
        var sent = await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = "accepted-edges", MessageAttributes = attrs });
        var received = await SqsFidelity.Collect(sqs, url);
        var bodies = received.Select(m => m.Body).Order(StringComparer.Ordinal).ToList();
        Ensure(bodies.SequenceEqual(["accepted-edges"]), $"the queue handed out bodies {SqsFidelity.Repr(bodies)}; only the legal-edge message was accepted");
        var msg = received[0];
        var values = (msg.MessageAttributes ?? []).ToDictionary(kv => kv.Key, kv => (kv.Value.DataType, kv.Value.StringValue));
        var wantValues = Legal.ToDictionary(kv => kv.Key, kv => ("String", kv.Value));
        Ensure(values.Count == wantValues.Count && wantValues.All(kv => values.TryGetValue(kv.Key, out var v) && v == kv.Value),
            $"attributes read back as {{{string.Join(", ", values.Select(kv => $"'{kv.Key}': {kv.Value}"))}}}, expected {{{string.Join(", ", wantValues.Select(kv => $"'{kv.Key}': {kv.Value}"))}}}");
        Ensure(msg.MD5OfMessageAttributes == sent.MD5OfMessageAttributes,
            $"receive digest '{msg.MD5OfMessageAttributes}' differs from the send digest '{sent.MD5OfMessageAttributes}'");
    }
}
