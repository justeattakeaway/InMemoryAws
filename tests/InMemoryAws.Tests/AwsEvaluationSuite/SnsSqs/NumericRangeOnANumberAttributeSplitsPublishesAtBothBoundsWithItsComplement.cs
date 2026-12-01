// Translated from behavioral/sns__sqs/check_numeric_range_on_a_number_attribute_splits_publishes_at_both_bounds_with_its_complement.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using SnsMessageAttributeValue = Amazon.SimpleNotificationService.Model.MessageAttributeValue;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.numeric-range-on-a-number-attribute-splits-publishes-at-both-bounds-with-its-complement</summary>
[Category("AwsEvaluationSuite")]
public sealed class NumericRangeOnANumberAttributeSplitsPublishesAtBothBoundsWithItsComplement
{
    private const string Tag = "numeric-range-split";

    // label -> the Number `amount` attribute value it is published with.
    private static readonly (string Label, string Amount)[] Publishes =
    [
        ("zero", "0"),
        ("just-above-zero", "0.00001"),
        ("negative", "-3"),
        ("mid", "75"),
        ("upper", "150"),
        ("upper-exponent", "1.5e2"),
        ("just-above-upper", "150.00001"),
    ];

    private static JsonObject InRange() => new() { ["amount"] = new JsonArray(new JsonObject { ["numeric"] = new JsonArray(">", 0, "<=", 150) }) };

    private static JsonObject OutOfRange() => new()
    {
        ["amount"] = new JsonArray(new JsonObject { ["numeric"] = new JsonArray("<=", 0) }, new JsonObject { ["numeric"] = new JsonArray(">", 150) }),
    };

    /// <summary>
    /// <c>numeric [">", 0, "&lt;=", 150]</c> on a Number attribute excludes 0, includes 150 (also as
    /// 1.5e2) and excludes 150.00001 at five-decimal precision; its complement subscription on the
    /// same topic receives every publish the range withheld.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.numeric-range-on-a-number-attribute-splits-publishes-at-both-bounds-with-its-complement")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;

        var topicArn = await CreateTopic(ctx, "sim2real-xsvc-numrange-", Tag);
        var (inUrl, inArn) = await CreateQueue(ctx, "sim2real-xsvc-numrange-in-", Tag, topicArn);
        var (outUrl, outArn) = await CreateQueue(ctx, "sim2real-xsvc-numrange-out-", Tag, topicArn);

        foreach (var (queueArn, policy) in new[] { (inArn, InRange()), (outArn, OutOfRange()) })
        {
            await Subscribe(ctx, topicArn, queueArn, new() { ["RawMessageDelivery"] = "true", ["FilterPolicy"] = policy.ToJsonString() });
        }

        foreach (var (label, amount) in Publishes)
        {
            await sns.PublishAsync(new PublishRequest
            {
                TopicArn = topicArn, Message = label,
                MessageAttributes = new() { ["amount"] = new SnsMessageAttributeValue { DataType = "Number", StringValue = amount } },
            });
        }

        HashSet<string> wantIn = ["just-above-zero", "mid", "upper", "upper-exponent"];
        HashSet<string> wantOut = ["zero", "negative", "just-above-upper"];
        var seen = await Gather(ctx, new() { [inUrl] = wantIn, [outUrl] = wantOut });
        await AssertDrained(ctx, inUrl, "(0, 150]");
        await AssertDrained(ctx, outUrl, "<=0 or >150");

        Ensure(seen[inUrl].ToHashSet().SetEquals(wantIn),
            $"(0, 150] subscription received {Py.Repr(SortedSet(seen[inUrl]))}, expected exactly {Py.Repr(SortedSet(wantIn))}");
        Ensure(seen[outUrl].ToHashSet().SetEquals(wantOut),
            $"<=0 or >150 subscription received {Py.Repr(SortedSet(seen[outUrl]))}, expected exactly {Py.Repr(SortedSet(wantOut))}");
    }
}
