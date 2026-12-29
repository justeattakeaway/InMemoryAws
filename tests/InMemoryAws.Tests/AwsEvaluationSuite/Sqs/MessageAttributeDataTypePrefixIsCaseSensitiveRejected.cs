// Translated from behavioral/sqs/check_message_attribute_data_type_prefix_is_case_sensitive_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SqsQueueProbes;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.message-attribute-data-type-prefix-is-case-sensitive-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class MessageAttributeDataTypePrefixIsCaseSensitiveRejected
{
    private const string Check = "message-attribute-data-type-prefix-is-case-sensitive-rejected";
    private const string Attr = "Kind";

    // Each wrongly cased type, paired with the correctly cased type and the value field it takes.
    private static readonly (string Wrong, SqsAttributeDict Right)[] Cases =
    [
        ("string", new("String", "alpha")),
        ("STRING", new("String", "beta")),
        ("number", new("Number", "42")),
        ("NUMBER", new("Number", "7")),
        ("binary", new("Binary", BinaryValue: [0x00, 0x01])),
        ("bINARY", new("Binary", BinaryValue: [0xff])),
    ];

    /// <summary>
    /// A message attribute type prefix matches String, Number and Binary case-sensitively: each
    /// wrongly cased prefix is refused and enqueues nothing, while the correctly cased type is stored.
    /// Every refused send precedes the last accepted one in one FIFO message group, bounding its absence.
    /// </summary>
    [Test]
    [DisplayName("sqs.message-attribute-data-type-prefix-is-case-sensitive-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-behav-dtcase-");
        name = name[..Math.Min(70, name.Length)] + ".fifo";
        var url = await Create(ctx, sqs, name, Check, new() { ["FifoQueue"] = "true", ["ContentBasedDeduplication"] = "true" });
        Ensure(url.TrimEnd('/').EndsWith($"/{ctx.Account}/{name}", StringComparison.Ordinal), $"queue URL has an unexpected form: '{url}'");
        await UntilUsable(sqs, url);

        const string want = $"The type of message (user) attribute '{Attr}' is invalid. You must use only the " +
            "following supported type prefixes: Binary, Number, String.";
        var accepted = new Dictionary<string, SqsAttributeDict>();
        foreach (var (wrong, right) in Cases)
        {
            var got = await SqsFidelity.Refusal(() => sqs.SendMessageAsync(new SendMessageRequest
            {
                QueueUrl = url, MessageBody = $"refused-{wrong}", MessageGroupId = "g",
                MessageAttributes = new() { [Attr] = (right with { DataType = wrong }).ToMessageAttribute() },
            }));
            Ensure(got == ("InvalidParameterValue", want),
                $"DataType '{wrong}': expected ('InvalidParameterValue', '{want}'), got {got}");
            var body = $"accepted-{wrong}";
            await sqs.SendMessageAsync(new SendMessageRequest
            {
                QueueUrl = url, MessageBody = body, MessageGroupId = "g", MessageAttributes = new() { [Attr] = right.ToMessageAttribute() },
            });
            accepted[body] = right;
        }

        var seen = await DrainUntil(sqs, url, accepted.Keys.ToHashSet(), Budget(ctx, 5.0, 60.0, 20.0));
        // One group delivers in send order: a refused send that was stored would precede the last twin.
        var refusedSeen = seen.Keys.Where(b => b.StartsWith("refused-", StringComparison.Ordinal)).ToList();
        Ensure(refusedSeen.Count == 0, $"refused sends were enqueued anyway: {Sorted(refusedSeen)}");
        foreach (var (body, sent) in accepted)
        {
            var back = ScalarView(seen[body].GetValueOrDefault(Attr));
            Ensure(Py.Equal(back, sent.View()), $"{body}: attribute read back as {Py.Repr(back)}, sent {Py.Repr(sent.View())}");
        }
    }

    /// <summary>The attribute's DataType, StringValue and BinaryValue.</summary>
    internal static Dictionary<string, object?> ScalarView(MessageAttributeValue? value) =>
        SqsAttributeDict.View(value).Where(kv => kv.Key is "DataType" or "StringValue" or "BinaryValue").ToDictionary(kv => kv.Key, kv => kv.Value);

    /// <summary>Receive and delete until every body in <paramref name="bodies"/> arrived; body -> its message attributes.</summary>
    private static async Task<Dictionary<string, Dictionary<string, MessageAttributeValue>>> DrainUntil(
        AmazonSQSClient sqs, string url, HashSet<string> bodies, double timeoutS)
    {
        var seen = new Dictionary<string, Dictionary<string, MessageAttributeValue>>();
        var clock = FidelityTime.StartNew();
        while (!bodies.IsSubsetOf(seen.Keys))
        {
            if (clock.Elapsed.TotalSeconds > timeoutS)
            {
                throw Fail($"bodies {Sorted(bodies.Except(seen.Keys))} never arrived in {timeoutS:0}s; received {Sorted(seen.Keys)}");
            }

            foreach (var msg in await Receive(sqs, url, max: 10, wait: 2, attributes: ["All"], visibility: 120))
            {
                seen[msg.Body] = msg.MessageAttributes ?? [];
                await Delete(sqs, url, msg);
            }
        }

        return seen;
    }
}
