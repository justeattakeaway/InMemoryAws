// Translated from behavioral/sqs/check_message_attribute_type_without_a_dot_before_its_label_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SqsQueueProbes;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.message-attribute-type-without-a-dot-before-its-label-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class MessageAttributeTypeWithoutADotBeforeItsLabelRejected
{
    private const string Check = "message-attribute-type-without-a-dot-before-its-label-rejected";
    private const string Key = "Shape";

    // A base type run straight into a label, and the same label behind the dot the custom form needs.
    // "String..x" keeps a label that itself begins with a dot.
    private static readonly (string Joined, SqsAttributeDict Dotted)[] Pairs =
    [
        ("Stringify", new("String.ify", "text")),
        ("String-json", new("String.-json", "{}")),
        ("Numbers", new("Number.s", "3.5")),
        ("BinaryData", new("Binary.Data", BinaryValue: [0x10, 0x20])),
        ("Stringx", new("String..x", "dotted")),
    ];

    /// <summary>
    /// A custom attribute type needs a dot between the base type and its label: 'Stringify' or
    /// 'Numbers' is refused, while 'String.ify', 'Number.s' and 'String..x' are stored verbatim.
    /// Every refused send precedes the last accepted one in one FIFO message group, bounding its absence.
    /// </summary>
    [Test]
    [DisplayName("sqs.message-attribute-type-without-a-dot-before-its-label-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var qname = FidelityContext.UniqueName("sim2real-behav-dtdot-");
        qname = qname[..Math.Min(70, qname.Length)] + ".fifo";
        var url = await Create(ctx, sqs, qname, Check, new() { ["FifoQueue"] = "true", ["ContentBasedDeduplication"] = "true" });
        Ensure(url.TrimEnd('/').EndsWith($"/{ctx.Account}/{qname}", StringComparison.Ordinal), $"unexpected queue URL form '{url}'");
        await UntilUsable(sqs, url);

        (string?, string) expectedRefusal = ("InvalidParameterValue",
            $"The type of message (user) attribute '{Key}' is invalid. You must use only the " +
            "following supported type prefixes: Binary, Number, String.");
        var stored = new Dictionary<string, SqsAttributeDict>();
        foreach (var (joined, dotted) in Pairs)
        {
            var got = await SqsFidelity.Refusal(() => sqs.SendMessageAsync(new SendMessageRequest
            {
                QueueUrl = url, MessageBody = $"no-dot {joined}", MessageGroupId = "g",
                MessageAttributes = new() { [Key] = (dotted with { DataType = joined }).ToMessageAttribute() },
            }));
            Ensure(got == expectedRefusal, $"DataType '{joined}': wanted {expectedRefusal}, got {got}");
            var reply = await sqs.SendMessageAsync(new SendMessageRequest
            {
                QueueUrl = url, MessageBody = $"dot {dotted.DataType}", MessageGroupId = "g",
                MessageAttributes = new() { [Key] = dotted.ToMessageAttribute() },
            });
            Ensure(reply.MD5OfMessageAttributes is { Length: 32 }, $"{dotted.DataType}: no attribute digest in '{reply.MD5OfMessageAttributes}'");
            stored[$"dot {dotted.DataType}"] = dotted;
        }

        var pollCap = Budget(ctx, 5.0, 60.0, 20.0);
        var clock = FidelityTime.StartNew();
        var arrived = new Dictionary<string, Dictionary<string, object?>>();
        while (!stored.Keys.All(arrived.ContainsKey))
        {
            Ensure(clock.Elapsed.TotalSeconds < pollCap,
                $"accepted messages {Sorted(stored.Keys.Except(arrived.Keys))} not received in {pollCap:0}s");
            foreach (var msg in await Receive(sqs, url, max: 10, wait: 2, visibility: 120, attributes: [Key]))
            {
                arrived[msg.Body] = SqsAttributeDict.View(msg.MessageAttributes?.GetValueOrDefault(Key));
                await Delete(sqs, url, msg);
            }
        }

        // One group delivers in send order: a refused send that was stored would precede the last one.
        var leaked = arrived.Keys.Where(b => b.StartsWith("no-dot ", StringComparison.Ordinal)).ToList();
        Ensure(leaked.Count == 0, $"refused sends were delivered: {Sorted(leaked)}");
        foreach (var (body, sent) in stored)
        {
            var want = sent.View();
            var echoed = arrived[body].Where(kv => want.ContainsKey(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value);
            Ensure(Py.Equal(echoed, want), $"'{body}': read back {Py.Repr(arrived[body])}, sent {Py.Repr(want)}");
        }
    }
}
