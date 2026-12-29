// Translated from behavioral/sqs/check_message_attribute_type_with_surrounding_whitespace_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SqsQueueProbes;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.message-attribute-type-with-surrounding-whitespace-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class MessageAttributeTypeWithSurroundingWhitespaceRejected
{
    private const string Check = "message-attribute-type-with-surrounding-whitespace-rejected";
    private static readonly string[] Padded = [" String", "String ", " Number", "Number "];

    /// <summary>
    /// SendMessage does not trim a message attribute type: a leading or trailing space on String or
    /// Number is refused as an unsupported type and nothing is enqueued; the bare type is accepted.
    /// The control goes last in one FIFO message group, so its arrival bounds the refused sends.
    /// </summary>
    [Test]
    [DisplayName("sqs.message-attribute-type-with-surrounding-whitespace-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var queue = FidelityContext.UniqueName("sim2real-behav-dtpad-");
        queue = queue[..Math.Min(70, queue.Length)] + ".fifo";
        var url = await Create(ctx, sqs, queue, Check, new() { ["FifoQueue"] = "true", ["ContentBasedDeduplication"] = "true" });
        Ensure(url.TrimEnd('/').EndsWith($"/{ctx.Account}/{queue}", StringComparison.Ordinal), $"queue URL '{url}' lacks its name");
        await UntilUsable(sqs, url);

        foreach (var padded in Padded)
        {
            var attr = padded.Trim() == "String" ? "Tag" : "Count";
            var got = await SqsFidelity.Refusal(() => sqs.SendMessageAsync(new SendMessageRequest
            {
                QueueUrl = url, MessageBody = $"padded[{padded}]", MessageGroupId = "g",
                MessageAttributes = new() { [attr] = new() { DataType = padded, StringValue = "1" } },
            }), $"a padded type was accepted: '{padded}'");
            (string?, string) want = ("InvalidParameterValue",
                $"The type of message (user) attribute '{attr}' is invalid. You must use only the " +
                "following supported type prefixes: Binary, Number, String.");
            Ensure(got == want, $"DataType '{padded}': expected {want}, got {got}");
        }

        var control = await sqs.SendMessageAsync(new SendMessageRequest
        {
            QueueUrl = url, MessageBody = "bare", MessageGroupId = "g",
            MessageAttributes = new()
            {
                ["Tag"] = new() { DataType = "String", StringValue = "1" }, ["Count"] = new() { DataType = "Number", StringValue = "1" },
            },
        });
        Ensure(control.MessageId.Length == 36, $"control send returned no message id: '{control.MessageId}'");

        var budget = Budget(ctx, 5.0, 60.0, 20.0);
        var clock = FidelityTime.StartNew();
        var bodies = new Dictionary<string, Dictionary<string, MessageAttributeValue>>();
        while (!bodies.ContainsKey("bare"))
        {
            Ensure(clock.Elapsed.TotalSeconds < budget, $"the control message never arrived; got {Sorted(bodies.Keys)}");
            foreach (var msg in await Receive(sqs, url, max: 10, wait: 2, visibility: 120, attributes: ["All"]))
            {
                bodies[msg.Body] = msg.MessageAttributes ?? [];
                await Delete(sqs, url, msg);
            }
        }

        // One group delivers in send order: a padded send that was enqueued would precede the control.
        Ensure(bodies.Count == 1, $"refused sends were delivered ahead of the control: {Sorted(bodies.Keys)}");
        var types = bodies["bare"].ToDictionary(a => a.Key, a => a.Value.DataType);
        Ensure(Py.Equal(types, new Dictionary<string, string> { ["Tag"] = "String", ["Count"] = "Number" }),
            $"control attribute types read back {Py.Repr(types)}");
    }
}
