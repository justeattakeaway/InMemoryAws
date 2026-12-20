// Translated from behavioral/sns__sqs/check_cidr_attribute_policy_past_32_bits_is_rejected_and_a_24_block_matches_array_members.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using SnsMessageAttributeValue = Amazon.SimpleNotificationService.Model.MessageAttributeValue;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.cidr-attribute-policy-past-32-bits-is-rejected-and-a-24-block-matches-array-members</summary>
[Category("AwsEvaluationSuite")]
public sealed class CidrAttributePolicyPast32BitsIsRejectedAndA24BlockMatchesArrayMembers
{
    private const string Check = "cidr-attribute-policy-past-32-bits-is-rejected-and-a-24-block-matches-array-members";

    private const string Refused = """{"origin": [{"cidr": "10.20.30.0/33"}]}""";

    private const string Block = """{"origin": [{"cidr": "10.20.30.0/24"}]}""";

    // label -> (DataType, StringValue) of the "origin" attribute.
    private static readonly (string Label, string DataType, string Value)[] Cases =
    [
        ("inside-first", "String", "10.20.30.0"),
        ("inside-last", "String", "10.20.30.255"),
        ("array-one-inside", "String.Array", """["192.0.2.10", "10.20.30.77"]"""),
        ("neighbour-block", "String", "10.20.31.0"),
        ("array-none-inside", "String.Array", """["192.0.2.10", "10.20.29.255"]"""),
        ("not-an-address", "String", "10.20.30.x"),
    ];

    private static readonly HashSet<string> Passes = ["inside-first", "inside-last", "array-one-inside"];

    /// <summary>
    /// Subscribe refuses a <c>cidr</c> filter with a /33 prefix and creates no subscription; the same
    /// block at /24 is accepted and delivers addresses inside it, String.Array members included.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.cidr-attribute-policy-past-32-bits-is-rejected-and-a-24-block-matches-array-members")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var topicArn = await CreateTopic(ctx, "sim2real-xsvc-cidr-", Check);

        var (filteredUrl, filteredArn) = await CreateQueue(ctx, "sim2real-xsvc-cidr-f-", Check, topicArn);
        var (controlUrl, controlArn) = await CreateQueue(ctx, "sim2real-xsvc-cidr-c-", Check, topicArn);

        var (code, message) = await Refusal(() => sns.SubscribeAsync(new SubscribeRequest
        {
            TopicArn = topicArn, Protocol = "sqs", Endpoint = filteredArn, ReturnSubscriptionArn = true,
            Attributes = new() { ["RawMessageDelivery"] = "true", ["FilterPolicy"] = Refused },
        }));
        Ensure(code == "InvalidParameter", $"a /33 cidr filter was refused with {Py.Repr(code)}: {Py.Repr(message)}");
        const string expectedMessage = "Invalid parameter: Attributes Reason: FilterPolicy: IPv4 mask bits must be < 32";
        Ensure(message == expectedMessage, $"refusal message {Py.Repr(message)}, expected {Py.Repr(expectedMessage)}");
        Ensure((await ByTopic(ctx, topicArn)).Count == 0, "the refused Subscribe left a subscription on the topic");

        await Subscribe(ctx, topicArn, filteredArn, new() { ["RawMessageDelivery"] = "true", ["FilterPolicy"] = Block });
        await Subscribe(ctx, topicArn, controlArn, new() { ["RawMessageDelivery"] = "true" });

        foreach (var (label, dataType, value) in Cases)
        {
            await sns.PublishAsync(new PublishRequest
            {
                TopicArn = topicArn, Message = label,
                MessageAttributes = new()
                {
                    ["case"] = new SnsMessageAttributeValue { DataType = "String", StringValue = label },
                    ["origin"] = new SnsMessageAttributeValue { DataType = dataType, StringValue = value },
                },
            });
        }

        var all = Cases.Select(c => c.Label).ToHashSet();
        var (latency, controlSeen) = await CollectLabels(ctx, controlUrl, all);
        Ensure(SortedSet(controlSeen).SequenceEqual(SortedSet(all)),
            $"the unfiltered subscription received {Py.Repr(SortedSet(controlSeen))}, expected every case");

        var (_, filteredSeen) = await CollectLabels(ctx, filteredUrl, Passes);
        filteredSeen.AddRange(await AbsentFor(ctx, filteredUrl, latency));
        Ensure(SortedSet(filteredSeen).SequenceEqual(SortedSet(Passes)),
            $"cidr 10.20.30.0/24 subscription received {Py.Repr(SortedSet(filteredSeen))}, " +
            $"expected exactly {Py.Repr(SortedSet(Passes))}");
    }
}
