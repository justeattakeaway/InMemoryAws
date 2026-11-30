// Translated from behavioral/events/check_exists_true_rule_withholds_events_whose_leaf_sits_under_a_scalar_or_keyless_parent.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsLabelledRoutes;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.exists-true-rule-withholds-events-whose-leaf-sits-under-a-scalar-or-keyless-parent</summary>
[Category("AwsEvaluationSuite")]
public sealed class ExistsTrueRuleWithholdsEventsWhoseLeafSitsUnderAScalarOrKeylessParent
{
    private const string Check = "exists-true-rule-withholds-events-whose-leaf-sits-under-a-scalar-or-keyless-parent";

    private static readonly Case[] Cases =
    [
        new("parent-absent", "{}", false),
        new("parent-is-a-string", """{"order": "A-17"}""", false),
        new("parent-is-a-number", """{"order": 17}""", false),
        new("parent-object-without-the-key", """{"order": {"ref": "A-17"}}""", false),
        new("leaf-present", """{"order": {"id": "A-17"}}""", true),
    ];

    /// <summary>
    /// A leaf `exists: true` pattern withholds every event whose parent is absent, a scalar or an
    /// object without the key, and both TestEventPattern and a live rule deliver only the leaf.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events.exists-true-rule-withholds-events-whose-leaf-sits-under-a-scalar-or-keyless-parent")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        await EventsLabelledRoutes.Run(ctx, new Spec(
            Check,
            "exists",
            source => new JsonObject
            {
                ["source"] = new JsonArray(source),
                ["detail"] = new JsonObject { ["order"] = new JsonObject { ["id"] = new JsonArray(new JsonObject { ["exists"] = true }) } },
            },
            Cases,
            MarkedDetail,
            DescribeDetail,
            "exists",
            (filtered, expected) =>
                $"the exists:true rule delivered {Repr(filtered)}; only the leaf-present event " +
                $"{Repr(expected)} satisfies it"));
    }
}
