// Translated from behavioral/sns__sqs/check_or_branch_holding_a_nested_object_is_refused_for_attributes_and_delivers_under_body_scope.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.SQS.Model;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsMarkedPublishes;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsShapedResources;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.or-branch-holding-a-nested-object-is-refused-for-attributes-and-delivers-under-body-scope</summary>
[Category("AwsEvaluationSuite")]
public sealed class OrBranchHoldingANestedObjectIsRefusedForAttributesAndDeliversUnderBodyScope
{
    private const string Check = "or-branch-holding-a-nested-object-is-refused-for-attributes-and-delivers-under-body-scope";

    private const string NestedRefusal =
        "Invalid parameter: Attributes Reason: Filter policy scope MessageAttributes " +
        "does not support nested filter policy";

    // One flat branch and one branch that descends into an object.
    private const string Policy = """{"kind": ["order"], "$or": [{"tier": ["gold"]}, {"ship": {"mode": ["rush"]}}]}""";

    // Body fields (besides the marker) -> whether the body-scoped policy admits them.
    private static readonly (string Label, string Fields, bool Admitted)[] Bodies =
    [
        ("flat-branch", """ "kind": "order", "tier": "gold" """.Trim(), true),
        ("nested-branch", """ "kind": "order", "ship": {"mode": "rush"} """.Trim(), true),
        ("nested-miss", """ "kind": "order", "ship": {"mode": "slow"} """.Trim(), false),
        ("nested-key-flattened", """ "kind": "order", "mode": "rush" """.Trim(), false),
        ("conjunct-miss", """ "kind": "refund", "tier": "gold" """.Trim(), false),
    ];

    /// <summary>
    /// Subscribe refuses an attribute-scoped policy whose <c>$or</c> branch nests an object, with
    /// InvalidParameter and no subscription; under MessageBody scope the same policy delivers a body
    /// meeting <c>kind</c> and either branch, and withholds the rest.
    /// Reference: https://docs.aws.amazon.com/sns/latest/dg/and-or-logic.html
    /// Reference: https://docs.aws.amazon.com/sns/latest/dg/subscription-filter-policy-constraints.html
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.or-branch-holding-a-nested-object-is-refused-for-attributes-and-delivers-under-body-scope")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var topicArn = await MarkedTopic(ctx, "sim2real-xsvc-ornest-", Check);
        var (bodyUrl, bodyArn) = await MarkedQueue(ctx, topicArn, "orb", Check);
        var (fullUrl, fullArn) = await MarkedQueue(ctx, topicArn, "orall", Check);

        var (code, message) = await RefusedOr("the call was expected to be refused but returned",
            () => ctx.Sns.SubscribeAsync(RawSubscribe(topicArn, bodyArn, ("FilterPolicy", Policy))));
        Ensure((code, message) == ("InvalidParameter", NestedRefusal),
            $"an attribute-scoped $or branch holding an object was answered {Py.Repr(code)}: {Py.Repr(message)}");
        var endpoints = (await ByTopic(ctx, topicArn)).Select(s => s.Endpoint).ToList();
        Ensure(!endpoints.Contains(bodyArn), $"the refused Subscribe left a subscription for the queue among {endpoints.Count}");

        var sub = await MarkedSubscription(ctx, topicArn, bodyArn, "filtered ", ("FilterPolicy", Policy), ("FilterPolicyScope", "MessageBody"));
        await MarkedSubscription(ctx, topicArn, fullArn, "unfiltered ");

        var attrs = await SubscriptionAttributes(ctx, sub);
        Ensure(JsonNode.DeepEquals(JsonNode.Parse(attrs["FilterPolicy"]), JsonNode.Parse(Policy)),
            $"the body-scoped subscription holds {Py.Repr(attrs["FilterPolicy"])}, expected {ReprJson(JsonNode.Parse(Policy))}");
        Ensure(attrs["FilterPolicyScope"] == "MessageBody",
            $"the subscription reports scope {Py.Repr(attrs["FilterPolicyScope"])}, expected 'MessageBody'");

        await UntilProbeArrives(ctx, bodyUrl, "go", probe => Post(ctx, topicArn, probe, "\"kind\": \"order\", \"tier\": \"gold\""),
            "the body-scoped subscription never delivered an admitted body", Id);

        var caseOf = Bodies.ToDictionary(_ => FidelityContext.UniqueName("b-"), b => b);
        var admit = caseOf.Where(c => c.Value.Admitted).Select(c => c.Key).ToHashSet();
        var start = FidelityTime.StartNew();
        foreach (var (marker, (_, fields, _)) in caseOf)
        {
            await Post(ctx, topicArn, marker, fields);
        }

        var (onFull, onBody) = await MarkersOnBoth(ctx, start, fullUrl, bodyUrl, caseOf.Keys, admit, (full, body) =>
            $"after 120 s: unfiltered {full.Count}/{caseOf.Count}, filtered " +
            $"{body.Intersect(admit).Count()}/{admit.Count} of the admitted bodies", Id);

        var got = SortedSet(onBody.Select(m => caseOf[m].Label));
        var want = SortedSet(Bodies.Where(b => b.Admitted).Select(b => b.Label));
        Ensure(got.SequenceEqual(want), $"the body-scoped $or delivered {Py.Repr(got)}; expected exactly {Py.Repr(want)}");
        Ensure(onFull.SetEquals(caseOf.Keys), $"the unfiltered subscription received {onFull.Count} of {caseOf.Count} bodies");
    }

    /// <summary>The marker of a delivered body.</summary>
    private static string Id(Message message) => (string)JsonNode.Parse(message.Body)!["id"]!;

    private static async Task Post(FidelityContext ctx, string topicArn, string marker, string fields) =>
        await ctx.Sns.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = $"{{\"id\": \"{marker}\", {fields}}}" });
}
