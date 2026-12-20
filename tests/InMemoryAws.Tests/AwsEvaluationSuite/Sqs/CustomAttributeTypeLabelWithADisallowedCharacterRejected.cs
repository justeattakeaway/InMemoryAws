// Translated from behavioral/sqs/check_custom_attribute_type_label_with_a_disallowed_character_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.custom-attribute-type-label-with-a-disallowed-character-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CustomAttributeTypeLabelWithADisallowedCharacterRejected
{
    private const string Check = "custom-attribute-type-label-with-a-disallowed-character-rejected";
    private const string Gone = "AWS.SimpleQueueService.NonExistentQueue";
    private const string AttrName = "kind";
    private const string Allowed = "#x9 | #xA | #xD | [#x20-#xD7FF] | [#xE000-#xFFFD] | [#x10000-#x10FFFF]";

    // The legal neighbour: a custom label of spaces, punctuation and non-ASCII letters.
    private const string LegalType = "String.v1 \u00e9t\u00e9/x";

    /// <summary>
    /// SendMessage refuses a custom attribute DataType whose label holds a control character and
    /// enqueues nothing; a label of spaces, punctuation and non-ASCII letters is accepted and the
    /// DataType reads back unchanged.
    /// </summary>
    [Test]
    [DisplayName("sqs.custom-attribute-type-label-with-a-disallowed-character-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-typelabel-");
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = name, Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(SqsFidelity.Teardown(() => sqs.DeleteQueueAsync(url), Gone));

        var got = await SqsFidelity.Refusal(() => sqs.SendMessageAsync(new SendMessageRequest
        {
            QueueUrl = url, MessageBody = "refused-label",
            MessageAttributes = new() { [AttrName] = new() { DataType = "String.a\u0001b", StringValue = "v" } },
        }), "the send was expected to be refused but was accepted");
        var want = ("InvalidParameterValue",
            $"Message (user) attribute '{AttrName}' type contains invalid binary character '#x1'. " +
            $"You must use only the following sets of supported characters: {Allowed}.");
        Ensure(got == want, $"a DataType label holding #x1 gave {got}, expected {want}");

        var sent = await sqs.SendMessageAsync(new SendMessageRequest
        {
            QueueUrl = url, MessageBody = "accepted-label",
            MessageAttributes = new() { [AttrName] = new() { DataType = LegalType, StringValue = "v" } },
        });

        var received = await TakeAll(sqs, url);
        var bodies = received.Select(m => m.Body).Order(StringComparer.Ordinal).ToList();
        Ensure(bodies.SequenceEqual(["accepted-label"]), $"the queue handed out bodies {SqsFidelity.Repr(bodies)}; only the legal-label message was accepted");
        var attr = received[0].MessageAttributes[AttrName];
        Ensure((attr.DataType, attr.StringValue) == (LegalType, "v"), $"the custom-typed attribute read back as ({attr.DataType}, {attr.StringValue})");
        Ensure(received[0].MD5OfMessageAttributes == sent.MD5OfMessageAttributes,
            $"receive digest '{received[0].MD5OfMessageAttributes}' differs from the send digest '{sent.MD5OfMessageAttributes}'");
    }

    /// <summary>Messages handed out (and deleted) until two long polls in a row are empty after the first.</summary>
    internal static async Task<List<Message>> TakeAll(AmazonSQSClient sqs, string url)
    {
        List<Message> seen = [];
        var empty = 0;
        for (var i = 0; i < 12; i++)
        {
            var got = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2, MessageAttributeNames = ["All"],
            })).Messages ?? [];
            if (got.Count == 0)
            {
                empty++;
                if (empty == 2 && seen.Count > 0)
                {
                    return seen;
                }

                continue;
            }

            empty = 0;
            foreach (var msg in got)
            {
                seen.Add(msg);
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = msg.ReceiptHandle });
            }
        }

        return seen;
    }
}
