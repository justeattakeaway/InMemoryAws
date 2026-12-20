// Translated from behavioral/events/check_or_rule_withholds_events_that_satisfy_no_branch_or_fail_the_key_beside_it.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsTaggedRuleBesideTwin;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.or-rule-withholds-events-that-satisfy-no-branch-or-fail-the-key-beside-it</summary>
[Category("AwsEvaluationSuite")]
public sealed class OrRuleWithholdsEventsThatSatisfyNoBranchOrFailTheKeyBesideIt
{
    // (case, detail fields besides the tag, does the pattern match)
    private static readonly Case[] Cases =
    [
        new("zone-branch-only", """{"tier": "gold", "zone": "eu-north-1", "score": 12}""", "{'tier': 'gold', 'zone': 'eu-north-1', 'score': 12}", true),
        new("score-branch-at-bound", """{"tier": "gold", "zone": null, "score": 90}""", "{'tier': 'gold', 'zone': None, 'score': 90}", true),
        new("neither-branch", """{"tier": "gold", "zone": "us-east-1", "score": 89.5}""", "{'tier': 'gold', 'zone': 'us-east-1', 'score': 89.5}", false),
        new("branch-fields-absent", """{"tier": "gold"}""", "{'tier': 'gold'}", false),
        new("both-branches-wrong-key-beside", """{"tier": "silver", "zone": "eu-west-1", "score": 99}""", "{'tier': 'silver', 'zone': 'eu-west-1', 'score': 99}", false),
        new("case-and-type-near-misses", """{"tier": "gold", "zone": "EU-west-1", "score": "95"}""", "{'tier': 'gold', 'zone': 'EU-west-1', 'score': '95'}", false),
        new("branch-leaf-under-a-list", """{"tier": "gold", "zone": ["us-west-2", "ap-south-1"]}""", "{'tier': 'gold', 'zone': ['us-west-2', 'ap-south-1']}", false),
    ];

    /// <summary>
    /// A `$or` beside a plain key withholds events that satisfy no branch, miss a branch only by
    /// case or type, or fail the key beside it; one satisfied branch is enough, on a live rule too.
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events.or-rule-withholds-events-that-satisfy-no-branch-or-fail-the-key-beside-it")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);

        // detail.tier must be "gold" AND ($or: detail.zone starts with "eu-" OR detail.score >= 90).
        var outcome = await EventsTaggedRuleBesideTwin.Run(ctx, new Spec(
            "or-rule-withholds-events-that-satisfy-no-branch-or-fail-the-key-beside-it",
            "orrule",
            """{"tier": ["gold"], "$or": [{"zone": [{"prefix": "eu-"}]}, {"score": [{"numeric": [">=", 90]}]}]}""",
            Cases,
            "account-tiered",
            "c4b3a291-8f7e-4d6c-9b5a-1e2d3c4b5a69",
            "2023-11-05T08:15:30Z",
            "or",
            "tier-sink",
            "source-only rule",
            "$or rule"));
        var withheld = outcome.Every.Except(outcome.Matching).ToHashSet();
        var leaked = Sorted(outcome.Of("or").Intersect(withheld));
        Ensure(leaked.Count == 0, $"the $or rule delivered {Repr(leaked)}, which satisfy no branch");
        Ensure(
            outcome.Is("or", outcome.Matching),
            $"the $or rule delivered {Repr(Sorted(outcome.Of("or")))}, expected {Repr(Sorted(outcome.Matching))}");
        Ensure(
            outcome.Is("all", outcome.Every),
            $"the source-only rule delivered {Repr(Sorted(outcome.Of("all")))}, expected {Repr(Sorted(outcome.Every))}");
    }
}
