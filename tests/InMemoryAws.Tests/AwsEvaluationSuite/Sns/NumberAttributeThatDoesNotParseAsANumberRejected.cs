// Translated from behavioral/sns/check_number_attribute_that_does_not_parse_as_a_number_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SQS.Model;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsCheckSteps;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.number-attribute-that-does-not-parse-as-a-number-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class NumberAttributeThatDoesNotParseAsANumberRejected
{
    private const string Label = "sns-attr-number-cast";

    private static readonly string[] NotNumbers = ["sixteen", "0x10", " 16"];

    /// <summary>
    /// Publish refuses a Number attribute whose value is not a decimal number (text, hex, a
    /// leading space) with ParameterValueInvalid; nothing of it is delivered, 16 arrives as sent.
    /// Reference: https://docs.aws.amazon.com/sns/latest/dg/sns-message-attributes.html
    /// </summary>
    [Test]
    [DisplayName("sns.number-attribute-that-does-not-parse-as-a-number-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var topicArn = await CreateTopicNamed(ctx, FidelityContext.UniqueName("sim2real-sns-numcast-"), Label);
        var (url, queueArn) = await CreateQueue(ctx, "sim2real-sns-numcast-q-", Label, topicArn);
        var sub = await Subscribe(ctx, topicArn, queueArn, new() { ["RawMessageDelivery"] = "true" });
        Ensure(sub.StartsWith(topicArn + ":", StringComparison.Ordinal), $"subscription ARN {Py.Repr(sub)} is not under the topic");

        Task<PublishResponse> Publish(string body, string weight) => sns.PublishAsync(new PublishRequest
        {
            TopicArn = topicArn, Message = body,
            MessageAttributes = new() { ["weight"] = new() { DataType = "Number", StringValue = weight } },
        });

        var marker = FidelityContext.UniqueName("sim2real-sns-numcast-m-");
        const string expected = "Could not cast message attribute 'weight' value to number.";
        var refused = new List<string>();
        foreach (var (i, bad) in NotNumbers.Index())
        {
            var body = $"{marker}-refused-{i}";
            refused.Add(body);
            var got = await Refusal(() => Publish(body, bad), PublishRepr);
            Ensure(got == ("ParameterValueInvalid", expected),
                $"Number value {Py.Repr(bad)}: expected ParameterValueInvalid {Py.Repr(expected)}, got {Py.Repr(got)}");
        }

        var control = $"{marker}-accepted";
        await Publish(control, "16");
        var seen = await BodiesUntilControl(ctx, url, control);
        var weight = seen[control].MessageAttributes?.GetValueOrDefault("weight");
        Ensure((weight?.DataType, weight?.StringValue) == ("Number", "16"),
            $"the parseable Number must arrive as Number '16', got {Py.Repr((weight?.DataType, weight?.StringValue))}");
        var leaked = SortedSet(refused.Where(seen.ContainsKey));
        Ensure(leaked.Count == 0, $"refused publishes reached the queue: {Py.Repr(leaked)}");
        Ensure(seen.Keys.ToHashSet().SetEquals([control]), $"the queue received unexpected bodies: {Py.Repr(SortedSet(seen.Keys))}");
    }

    /// <summary>Receive and delete until <paramref name="wanted"/> arrived; returns each body's first message.</summary>
    private static async Task<Dictionary<string, Message>> BodiesUntilControl(FidelityContext ctx, string url, string wanted)
    {
        var budget = Within(ctx, 10.0, 90.0, 30.0);
        var clock = FidelityTime.StartNew();
        var seen = new Dictionary<string, Message>();
        while (!seen.ContainsKey(wanted))
        {
            if (Past(clock, budget))
            {
                throw Fail($"still waiting for {Py.Repr(new[] { wanted })}; received {Py.Repr(SortedSet(seen.Keys))}");
            }

            foreach (var message in await ReceiveAndDelete(ctx, url, messageAttributeNames: ["All"]))
            {
                seen.TryAdd(message.Body, message);
            }
        }

        return seen;
    }
}
