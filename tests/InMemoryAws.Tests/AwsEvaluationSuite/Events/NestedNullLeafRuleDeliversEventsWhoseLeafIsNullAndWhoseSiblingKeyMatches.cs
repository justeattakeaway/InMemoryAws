// Translated from behavioral/events/check_nested_null_leaf_rule_delivers_events_whose_leaf_is_null_and_whose_sibling_key_matches.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsTaggedRuleBesideTwin;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.nested-null-leaf-rule-delivers-events-whose-leaf-is-null-and-whose-sibling-key-matches</summary>
[Category("AwsEvaluationSuite")]
public sealed class NestedNullLeafRuleDeliversEventsWhoseLeafIsNullAndWhoseSiblingKeyMatches
{
    // (case, detail fields besides the tag, does the pattern match)
    private static readonly Case[] Cases =
    [
        new("null-leaf", """{"kind": "refund", "review": {"closedBy": null}}""", "{'kind': 'refund', 'review': {'closedBy': None}}", true),
        new("null-leaf-with-siblings", """{"kind": "refund", "review": {"closedBy": null, "notes": "x"}}""", "{'kind': 'refund', 'review': {'closedBy': None, 'notes': 'x'}}", true),
        new("null-leaf-in-object-array", """{"kind": "refund", "review": [{"closedBy": "agent-7"}, {"closedBy": null}]}""", "{'kind': 'refund', 'review': [{'closedBy': 'agent-7'}, {'closedBy': None}]}", true),
        new("null-leaf-other-kind", """{"kind": "charge", "review": {"closedBy": null}}""", "{'kind': 'charge', 'review': {'closedBy': None}}", false),
        new("leaf-is-a-name", """{"kind": "refund", "review": {"closedBy": "agent-7"}}""", "{'kind': 'refund', 'review': {'closedBy': 'agent-7'}}", false),
        new("leaf-missing", """{"kind": "refund", "review": {"notes": "x"}}""", "{'kind': 'refund', 'review': {'notes': 'x'}}", false),
        new("parent-is-null", """{"kind": "refund", "review": null}""", "{'kind': 'refund', 'review': None}", false),
    ];

    /// <summary>
    /// A `[null]` leaf two levels deep, ANDed with a sibling key, delivers events whose leaf is null
    /// (also inside an object array) and the sibling matches; a null parent or missing leaf does not.
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-event-patterns-null-values.html
    /// </summary>
    [Test]
    [DisplayName("events.nested-null-leaf-rule-delivers-events-whose-leaf-is-null-and-whose-sibling-key-matches")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);

        // detail.kind == "refund" AND detail.review.closedBy is JSON null
        var outcome = await EventsTaggedRuleBesideTwin.Run(ctx, new Spec(
            "nested-null-leaf-rule-delivers-events-whose-leaf-is-null-and-whose-sibling-key-matches",
            "nullleaf",
            """{"kind": ["refund"], "review": {"closedBy": [null]}}""",
            Cases,
            "payment-reviewed",
            "9e8d7c6b-5a49-4382-a716-b5c4d3e2f1a0",
            "2021-12-31T00:00:01Z",
            "leaf",
            "review-sink",
            "source-only rule",
            "null-leaf rule"));
        Ensure(
            outcome.Is("leaf", outcome.Matching),
            $"the null-leaf rule delivered {Repr(Sorted(outcome.Of("leaf")))}; the events it matches are {Repr(Sorted(outcome.Matching))}");
        Ensure(
            outcome.Is("all", outcome.Every),
            $"the source-only rule delivered {Repr(Sorted(outcome.Of("all")))}, expected {Repr(Sorted(outcome.Every))}");
    }
}
