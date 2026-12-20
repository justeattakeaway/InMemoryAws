// Translated from behavioral/events/check_numeric_range_rule_delivers_events_with_an_in_band_element_of_an_object_array.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsTaggedRuleBesideTwin;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.numeric-range-rule-delivers-events-with-an-in-band-element-of-an-object-array</summary>
[Category("AwsEvaluationSuite")]
public sealed class NumericRangeRuleDeliversEventsWithAnInBandElementOfAnObjectArray
{
    // (case, value of detail.lines, does {"lines": {"qty": [numeric > -2.5 and <= 40]}} match)
    private static readonly Case[] Cases =
    [
        new("closed-upper-bound", """{"lines": [{"qty": 40}]}""", "[{'qty': 40}]", true),
        new("negative-fraction-inside", """{"lines": [{"qty": -2.25}]}""", "[{'qty': -2.25}]", true),
        new("second-element-inside", """{"lines": [{"qty": 90}, {"qty": 7.5}]}""", "[{'qty': 90}, {'qty': 7.5}]", true),
        new("single-object-inside", """{"lines": {"qty": 12}}""", "{'qty': 12}", true),
        new("open-lower-bound", """{"lines": [{"qty": -2.5}]}""", "[{'qty': -2.5}]", false),
        new("just-above-upper", """{"lines": [{"qty": 40.001}]}""", "[{'qty': 40.001}]", false),
        new("quoted-number", """{"lines": [{"qty": "12"}]}""", "[{'qty': '12'}]", false),
        new("leaf-missing", """{"lines": [{"count": 12}]}""", "[{'count': 12}]", false),
    ];

    /// <summary>
    /// A numeric range under an array of objects matches when any element's leaf is in the band
    /// (open lower, closed upper bound) and never a quoted number; a live rule delivers the same set.
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events.numeric-range-rule-delivers-events-with-an-in-band-element-of-an-object-array")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var outcome = await EventsTaggedRuleBesideTwin.Run(ctx, new Spec(
            "numeric-range-rule-delivers-events-with-an-in-band-element-of-an-object-array",
            "numrange",
            """{"lines": {"qty": [{"numeric": [">", -2.5, "<=", 40]}]}}""",
            Cases,
            "inventory-line",
            "0f1e2d3c-4b5a-4968-8776-655443322110",
            "2024-06-01T12:00:00Z",
            "band",
            "sink",
            "source-only route",
            "band route"));
        Ensure(
            outcome.Is("band", outcome.Matching),
            $"the band rule delivered {Repr(Sorted(outcome.Of("band")))}; in-band events are {Repr(Sorted(outcome.Matching))}");
        Ensure(
            outcome.Is("all", outcome.Every),
            $"the source-only rule delivered {Repr(Sorted(outcome.Of("all")))}, expected {Repr(Sorted(outcome.Every))}");
    }
}
