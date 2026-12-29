// Translated from behavioral/sns__sqs/check_equals_ignore_case_with_a_numeric_operand_is_refused_and_its_string_form_delivers.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsMarkedPublishes;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsShapedResources;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.equals-ignore-case-with-a-numeric-operand-is-refused-and-its-string-form-delivers</summary>
[Category("AwsEvaluationSuite")]
public sealed class EqualsIgnoreCaseWithANumericOperandIsRefusedAndItsStringFormDelivers
{
    private const string Check = "equals-ignore-case-with-a-numeric-operand-is-refused-and-its-string-form-delivers";

    private const string Refused = """{"tier":[{"equals-ignore-case":7}]}""";

    private const string Legal = """{"tier": [{"equals-ignore-case": "7b"}]}""";

    // (DataType, StringValue) -> whether the string-operand policy admits it.
    private static readonly (string DataType, string Value, bool Admitted)[] Publishes =
    [
        ("String", "7b", true),
        ("String", "7B", true),
        ("String.Array", """["x", "7B"]""", true),
        ("String", "7", false),
        ("String", "7bb", false),
    ];

    /// <summary>
    /// Subscribe refuses <c>{"equals-ignore-case": 7}</c> with InvalidParameter and adds no subscription;
    /// the string operand "7b" is accepted and delivers 7b, 7B and an array holding 7B, not 7 or 7bb.
    /// Reference: https://docs.aws.amazon.com/sns/latest/dg/string-value-matching.html
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.equals-ignore-case-with-a-numeric-operand-is-refused-and-its-string-form-delivers")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var topicArn = await MarkedTopic(ctx, "sim2real-xsvc-eicn-", Check);
        var (pickyUrl, pickyArn) = await MarkedQueue(ctx, topicArn, "eic", Check);
        var (openUrl, openArn) = await MarkedQueue(ctx, topicArn, "open", Check);

        var (code, message) = await RefusedOr("expected a refusal, but the call returned",
            () => ctx.Sns.SubscribeAsync(RawSubscribe(topicArn, pickyArn, ("FilterPolicy", Refused))));
        // The parser reports the column just past the offending operand.
        var column = Refused.IndexOf(":7}", StringComparison.Ordinal) + 3;
        var expected = "Invalid parameter: Attributes Reason: FilterPolicy: equals-ignore-case match " +
            $"pattern must be a string\n at [Source: (String)\"{Refused}\"; line: 1, " +
            $"column: {column}]";
        Ensure((code, message) == ("InvalidParameter", expected),
            $"a numeric equals-ignore-case operand was answered {Py.Repr(code)}: {Py.Repr(message)}");
        var listed = (await ByTopic(ctx, topicArn)).Select(s => s.Endpoint).ToList();
        Ensure(!listed.Contains(pickyArn), $"the refused Subscribe still left a subscription for the queue: {listed.Count} listed");

        var sub = await MarkedSubscription(ctx, topicArn, pickyArn, "filtered ", ("FilterPolicy", Legal));
        await MarkedSubscription(ctx, topicArn, openArn, "unfiltered ");

        var held = JsonNode.Parse((await SubscriptionAttributes(ctx, sub))["FilterPolicy"]);
        Ensure(JsonNode.DeepEquals(held, JsonNode.Parse(Legal)),
            $"the accepted subscription holds {ReprJson(held)}, expected {ReprJson(JsonNode.Parse(Legal))}");

        await UntilProbeArrives(ctx, pickyUrl, "ready", probe => Publish(ctx, topicArn, probe, "String", "7B"),
            "the string-operand subscription never delivered a matching value");

        var tagged = Publishes.ToDictionary(_ => FidelityContext.UniqueName("e-"), p => p);
        var wanted = tagged.Where(t => t.Value.Admitted).Select(t => t.Key).ToHashSet();
        var t0 = FidelityTime.StartNew();
        foreach (var (marker, (dataType, value, _)) in tagged)
        {
            await Publish(ctx, topicArn, marker, dataType, value);
        }

        var (seenOpen, seenPicky) = await MarkersOnBoth(ctx, t0, openUrl, pickyUrl, tagged.Keys, wanted, (open, picky) =>
            $"after 120 s: unfiltered {open.Count}/{tagged.Count}, filtered " +
            $"{picky.Intersect(wanted).Count()}/{wanted.Count} of the matching publishes");

        var got = Sorted(seenPicky.Select(m => (tagged[m].DataType, tagged[m].Value)));
        var want = Sorted(Publishes.Where(p => p.Admitted).Select(p => (p.DataType, p.Value)));
        Ensure(got.SequenceEqual(want), $"equals-ignore-case \"7b\" delivered {Py.Repr(got)}; expected exactly {Py.Repr(want)}");
        Ensure(seenOpen.SetEquals(tagged.Keys), $"the unfiltered subscription received {seenOpen.Count} of {tagged.Count} publishes");
    }

    private static async Task Publish(FidelityContext ctx, string topicArn, string body, string dataType, string value) =>
        await ctx.Sns.PublishAsync(new PublishRequest
        {
            TopicArn = topicArn, Message = body,
            MessageAttributes = new() { ["tier"] = new() { DataType = dataType, StringValue = value } },
        });

    /// <summary>The pairs as Python's <c>sorted()</c> orders them.</summary>
    private static List<(string DataType, string Value)> Sorted(IEnumerable<(string DataType, string Value)> pairs) =>
        pairs.OrderBy(p => p.DataType, StringComparer.Ordinal).ThenBy(p => p.Value, StringComparer.Ordinal).ToList();
}
