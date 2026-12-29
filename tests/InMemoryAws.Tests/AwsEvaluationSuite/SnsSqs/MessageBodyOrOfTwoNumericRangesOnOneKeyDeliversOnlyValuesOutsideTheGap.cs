// Translated from behavioral/sns__sqs/check_message_body_or_of_two_numeric_ranges_on_one_key_delivers_only_values_outside_the_gap.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.SQS.Model;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsMarkedPublishes;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsShapedResources;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.message-body-or-of-two-numeric-ranges-on-one-key-delivers-only-values-outside-the-gap</summary>
[Category("AwsEvaluationSuite")]
public sealed class MessageBodyOrOfTwoNumericRangesOnOneKeyDeliversOnlyValuesOutsideTheGap
{
    private const string Check = "message-body-or-of-two-numeric-ranges-on-one-key-delivers-only-values-outside-the-gap";

    private const string Policy = """{"$or": [{"total": [{"numeric": [">", 100]}]}, {"total": [{"numeric": ["<", 0]}]}]}""";

    // The body's JSON after the marker, written as sent -> whether either range admits it.
    private static readonly (string Label, string Members, bool Admitted)[] Cases =
    [
        ("above-upper", "\"total\": 150", true),
        ("below-lower", "\"total\": -5", true),
        ("exponent-above", "\"total\": 1.5e2", true),
        ("at-upper", "\"total\": 100", false),
        ("at-lower", "\"total\": 0", false),
        ("inside-gap", "\"total\": 50", false),
        ("key-missing", "\"amount\": 150", false),
    ];

    /// <summary>
    /// A MessageBody <c>$or</c> of <c>&gt; 100</c> and <c>&lt; 0</c> on one key delivers 150, 1.5e2 and -5 and
    /// withholds 100, 0, 50 and a body without the key: each branch keeps its own strict bound.
    /// Reference: https://docs.aws.amazon.com/sns/latest/dg/and-or-logic.html
    /// Reference: https://docs.aws.amazon.com/sns/latest/dg/numeric-value-matching.html
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.message-body-or-of-two-numeric-ranges-on-one-key-delivers-only-values-outside-the-gap")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var topicArn = await MarkedTopic(ctx, "sim2real-xsvc-orrange-", Check);
        var (rangedUrl, rangedArn) = await MarkedQueue(ctx, topicArn, "rng", Check);
        var (plainUrl, plainArn) = await MarkedQueue(ctx, topicArn, "pln", Check);
        var sub = await MarkedSubscription(ctx, topicArn, rangedArn, "", ("FilterPolicy", Policy), ("FilterPolicyScope", "MessageBody"));
        await MarkedSubscription(ctx, topicArn, plainArn);

        var attrs = await SubscriptionAttributes(ctx, sub);
        Ensure(JsonNode.DeepEquals(JsonNode.Parse(attrs["FilterPolicy"]), JsonNode.Parse(Policy)),
            $"the subscription holds {Py.Repr(attrs["FilterPolicy"])}, expected {ReprJson(JsonNode.Parse(Policy))}");
        Ensure(attrs["FilterPolicyScope"] == "MessageBody",
            $"the subscription reports scope {Py.Repr(attrs["FilterPolicyScope"])}, expected 'MessageBody'");

        await UntilProbeArrives(ctx, rangedUrl, "rdy", probe => Put(ctx, topicArn, probe, "\"total\": 999"),
            "the body-scoped numeric subscription never delivered an admitted total", Ref);

        var refs = Cases.ToDictionary(_ => FidelityContext.UniqueName("n-"), c => c);
        var should = refs.Where(r => r.Value.Admitted).Select(r => r.Key).ToHashSet();
        var began = FidelityTime.StartNew();
        foreach (var (marker, (_, rest, _)) in refs)
        {
            await Put(ctx, topicArn, marker, rest);
        }

        var (plainSeen, rangedSeen) = await MarkersOnBoth(ctx, began, plainUrl, rangedUrl, refs.Keys, should, (plain, ranged) =>
            $"after 120 s: unfiltered {plain.Count}/{refs.Count}, filtered " +
            $"{ranged.Intersect(should).Count()}/{should.Count} of the admitted totals", Ref);

        var got = SortedSet(rangedSeen.Select(r => refs[r].Label));
        var want = SortedSet(Cases.Where(c => c.Admitted).Select(c => c.Label));
        Ensure(got.SequenceEqual(want), $"the two-range $or delivered {Py.Repr(got)}; expected exactly {Py.Repr(want)}");
        Ensure(plainSeen.SetEquals(refs.Keys), $"the unfiltered subscription received {plainSeen.Count} of {refs.Count} bodies");
    }

    /// <summary>The marker of a delivered body.</summary>
    private static string Ref(Message message) => (string)JsonNode.Parse(message.Body)!["ref"]!;

    /// <summary>Publish <c>{"ref": marker, rest}</c>, keeping the number's spelling exactly as written.</summary>
    private static async Task Put(FidelityContext ctx, string topicArn, string marker, string rest) =>
        await ctx.Sns.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = $"{{\"ref\": \"{marker}\", {rest}}}" });
}
