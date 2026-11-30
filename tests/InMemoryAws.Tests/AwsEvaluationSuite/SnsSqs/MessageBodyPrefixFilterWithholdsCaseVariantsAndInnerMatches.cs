// Translated from behavioral/sns__sqs/check_message_body_prefix_filter_withholds_case_variants_and_inner_matches.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.message-body-prefix-filter-withholds-case-variants-and-inner-matches</summary>
[Category("AwsEvaluationSuite")]
public sealed class MessageBodyPrefixFilterWithholdsCaseVariantsAndInnerMatches
{
    private const string Tag = "sns-body-prefix";
    private const string Prefix = "inv-";

    // label -> the body's doc.ref value; a number is sent as a JSON number, not a string.
    private static readonly (string Label, JsonNode Ref)[] Refs =
    [
        ("starts", "inv-20931"),
        ("only_prefix", "inv-"),
        ("upper", "INV-20931"),
        ("inner", "pre-inv-20931"),
        ("short", "inv"),
        ("underscore", "inv_20931"),
        ("number", 20931),
    ];

    private static readonly HashSet<string> StartsWith = ["starts", "only_prefix"];

    /// <summary>
    /// A MessageBody <c>prefix</c> filter withholds an upper-cased prefix, the prefix in mid-string, a
    /// value one character short, a lookalike separator and a JSON number, while values that start
    /// with the prefix, the prefix alone included, reach the queue.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.message-body-prefix-filter-withholds-case-variants-and-inner-matches")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;

        var topicArn = await CreateTopic(ctx, "sim2real-xsvc-pfx-", Tag);
        var (allUrl, allArn) = await CreateQueue(ctx, "sim2real-xsvc-pfxall-", Tag, topicArn);
        var (pfxUrl, pfxArn) = await CreateQueue(ctx, "sim2real-xsvc-pfxflt-", Tag, topicArn);

        await Subscribe(ctx, topicArn, allArn, new() { ["RawMessageDelivery"] = "true" });
        var policy = new JsonObject { ["doc"] = new JsonObject { ["ref"] = new JsonArray(new JsonObject { ["prefix"] = Prefix }) } };
        var pfxSub = await Subscribe(ctx, topicArn, pfxArn, new()
        {
            ["RawMessageDelivery"] = "true", ["FilterPolicyScope"] = "MessageBody", ["FilterPolicy"] = policy.ToJsonString(),
        });

        var stored = JsonNode.Parse((await sns.GetSubscriptionAttributesAsync(new GetSubscriptionAttributesRequest { SubscriptionArn = pfxSub }))
            .Attributes["FilterPolicy"]);
        Ensure(JsonNode.DeepEquals(stored, policy),
            $"the stored FilterPolicy reads {ReprJson(stored)}, expected {ReprJson(policy)}");

        var started = FidelityTime.StartNew();
        foreach (var (label, @ref) in Refs)
        {
            var body = new JsonObject { ["label"] = label, ["doc"] = new JsonObject { ["ref"] = @ref.DeepClone() } };
            await sns.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = body.ToJsonString() });
        }

        var delivered = await BarrierDeliveries(ctx, started, topicArn, allUrl, pfxUrl, Refs.Select(r => r.Label).ToList(), StartsWith,
            "prefix", "{\"label\": \"closer\", \"doc\": {\"ref\": \"inv-closer\"}}",
            "the prefix queue never received the trailing publish whose ref starts with the prefix");

        Ensure(delivered.SetEquals(StartsWith),
            $"the 'inv-' prefix filter delivered {Py.Repr(SortedSet(delivered))}; expected {Py.Repr(SortedSet(StartsWith))}");
    }
}
