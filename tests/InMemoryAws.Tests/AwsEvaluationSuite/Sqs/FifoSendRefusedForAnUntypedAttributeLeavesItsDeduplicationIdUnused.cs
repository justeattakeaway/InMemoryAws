// Translated from behavioral/sqs/check_fifo_send_refused_for_an_untyped_attribute_leaves_its_deduplication_id_unused.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SqsQueueProbes;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.fifo-send-refused-for-an-untyped-attribute-leaves-its-deduplication-id-unused</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoSendRefusedForAnUntypedAttributeLeavesItsDeduplicationIdUnused
{
    private const string Check = "fifo-send-refused-for-an-untyped-attribute-leaves-its-deduplication-id-unused";

    /// <summary>
    /// A FIFO send SQS refuses for an attribute with no type does not register its deduplication
    /// id: the corrected send with that id is enqueued and delivered, and only a repeat of the
    /// accepted send is deduplicated to its MessageId.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/SQSDeveloperGuide/using-messagededuplicationid-property.html
    /// </summary>
    [Test]
    [DisplayName("sqs.fifo-send-refused-for-an-untyped-attribute-leaves-its-deduplication-id-unused")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = await Create(ctx, sqs, FidelityContext.UniqueName("sim2real-fifoattr-") + ".fifo", Check, new() { ["FifoQueue"] = "true" });

        var dedup = FidelityContext.UniqueName("dedup-");
        Task<SendMessageResponse> Send(string body, SqsAttributeDict step) => sqs.SendMessageAsync(new SendMessageRequest
        {
            QueueUrl = url, MessageGroupId = "g1", MessageDeduplicationId = dedup, MessageBody = body,
            MessageAttributes = new() { ["step"] = step.ToMessageAttribute() },
        });

        var got = await SqsFidelity.Refusal(() => Send("untyped", new(null, "one")), "the send was accepted, expected a refusal");
        (string?, string) want = ("InvalidParameterValue", "Message (user) attribute 'step' must contain a non-empty attribute type.");
        Ensure(got == want, $"the untyped send gave {got}, expected {want}");

        var typed = new SqsAttributeDict("String", "one");
        var accepted = await Send("typed", typed);
        Ensure(FullMatch(Uuid, accepted.MessageId), $"the corrected send's MessageId '{accepted.MessageId}' is not a UUID");
        Ensure(FullMatch("[0-9]+", accepted.SequenceNumber), $"the corrected send's SequenceNumber '{accepted.SequenceNumber}' is not all digits");
        var repeat = await Send("typed", typed);
        Ensure(repeat.MessageId == accepted.MessageId,
            $"a repeat of the accepted send got MessageId '{repeat.MessageId}', expected the " +
            $"accepted send's '{accepted.MessageId}'; the id was not deduplicated");

        var budget = Budget(ctx, 5.0, 60.0, 20.0);
        var clock = FidelityTime.StartNew();
        List<Message> delivered = [];
        while (delivered.Count == 0)
        {
            if (clock.Elapsed.TotalSeconds > budget)
            {
                throw Fail("the corrected send was never delivered");
            }

            delivered = await Receive(sqs, url, max: 10, wait: 2, visibility: 120, attributes: ["All"]);
        }

        var summary = delivered.Select(m => (m.Body, m.MessageId == accepted.MessageId)).ToList();
        Ensure(summary.SequenceEqual([("typed", true)]),
            $"delivered (body, is-accepted-id) pairs were {Py.Repr(summary)}, expected [('typed', True)]");
        var attr = delivered[0].MessageAttributes?.GetValueOrDefault("step");
        Ensure((attr?.DataType, attr?.StringValue) == ("String", "one"),
            $"the delivered attribute was {Py.Repr(SqsAttributeDict.View(attr))}, expected String 'one'");
    }
}
