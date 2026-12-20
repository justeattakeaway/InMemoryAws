// Translated from behavioral/sqs/check_custom_type_label_outside_the_xml_character_set_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.custom-type-label-outside-the-xml-character-set-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CustomTypeLabelOutsideTheXmlCharacterSetRejected
{
    private const string Check = "custom-type-label-outside-the-xml-character-set-rejected";
    private const string Gone = "AWS.SimpleQueueService.NonExistentQueue";
    private const string Permitted = "#x9 | #xA | #xD | [#x20-#xD7FF] | [#xE000-#xFFFD] | [#x10000-#x10FFFF]";

    // Legal neighbours of the refused code points, each in a custom label of its own base type.
    private static readonly Dictionary<string, (string DataType, string Value)> Kept = new()
    {
        ["s"] = ("String.tab\there", "plain"),
        ["n"] = ("Number.top\U0010ffff", "42"),
        ["e"] = ("String.\ud7ff\ue000\ufffd", "edges"),
    };

    /// <summary>
    /// A custom data type label holding a code point outside the XML character set is refused
    /// and enqueues nothing, while labels built from the set's edge characters are delivered with
    /// the DataType exactly as sent.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/SQSDeveloperGuide/sqs-message-metadata.html
    /// </summary>
    [Test]
    [DisplayName("sqs.custom-type-label-outside-the-xml-character-set-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-typelabel-"), Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(SqsFidelity.Teardown(() => sqs.DeleteQueueAsync(url), Gone));

        await sqs.SendMessageAsync(new SendMessageRequest
        {
            QueueUrl = url, MessageBody = "labels-kept",
            MessageAttributes = Kept.ToDictionary(kv => kv.Key, kv => new MessageAttributeValue { DataType = kv.Value.DataType, StringValue = kv.Value.Value }),
        });

        foreach (var (ch, shown) in new[] { ("\u0001", "#x1"), ("\uffff", "#xFFFF") })
        {
            var dtype = $"String.bad{ch}label";
            var got = await SqsFidelity.Refusal(() => sqs.SendMessageAsync(new SendMessageRequest
            {
                QueueUrl = url, MessageBody = $"refused-{shown}",
                MessageAttributes = new() { ["kind"] = new() { DataType = dtype, StringValue = "v" } },
            }), "the send was expected to be refused, but it was accepted");
            var want = $"Message (user) attribute 'kind' type contains invalid binary character '{shown}'. " +
                $"You must use only the following sets of supported characters: {Permitted}.";
            Ensure(got == ("InvalidParameterValue", want),
                $"a custom label holding {shown}: expected ('InvalidParameterValue', '{want}'), got {got}");
        }

        var delivered = await Drain(sqs, url, 1);
        var bodies = delivered.Select(m => m.Body).ToList();
        Ensure(bodies.SequenceEqual(["labels-kept"]), $"only the message with legal labels belongs in the queue; received bodies {SqsFidelity.Repr(bodies)}");
        var attrs = delivered[0].MessageAttributes ?? [];
        var seen = attrs.ToDictionary(kv => kv.Key, kv => (kv.Value.DataType, kv.Value.StringValue));
        Ensure(seen.Count == Kept.Count && Kept.All(kv => seen.TryGetValue(kv.Key, out var s) && s == kv.Value),
            $"the custom labels did not round-trip exactly: {{{string.Join(", ", seen.Select(kv => $"'{kv.Key}': {kv.Value}"))}}}");
    }

    /// <summary>Receive and delete until <paramref name="want"/> messages arrived and one more poll comes back empty.</summary>
    private static async Task<List<Message>> Drain(AmazonSQSClient sqs, string url, int want)
    {
        List<Message> got = [];
        var deadline = FidelityTime.StartNew();
        while (deadline.Elapsed < TimeSpan.FromSeconds(40))
        {
            var batch = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2, MessageAttributeNames = ["All"],
            })).Messages ?? [];
            if (batch.Count == 0 && got.Count >= want)
            {
                return got;
            }

            foreach (var m in batch)
            {
                got.Add(m);
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
            }
        }

        throw Fail($"the queue did not settle in 40 s; received {got.Count} of {want}");
    }
}
