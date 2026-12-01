// Translated from behavioral/events/check_exists_matches_on_the_resources_field_inside_or_and_beside_a_value_alternative.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.exists-matches-on-the-resources-field-inside-or-and-beside-a-value-alternative</summary>
[Category("AwsEvaluationSuite")]
public sealed class ExistsMatchesOnTheResourcesFieldInsideOrAndBesideAValueAlternative
{
    private const string Check = "exists-matches-on-the-resources-field-inside-or-and-beside-a-value-alternative";
    private const string Source = "sim2real.billing";
    private const string Arn = "arn:aws:s3:::sim2real-example-bucket";

    // Each rule judges only its own detail-type, so one queue tells the verdicts apart.
    private static readonly (string DetailType, string Fragment)[] Patterns =
    [
        ("SubscriptionResources", """{"resources": [{"exists": true}]}"""),
        ("SubscriptionEitherField", """{"detail": {"$or": [{"tier": [{"exists": true}]}, {"plan": [{"exists": true}]}]}}"""),
        ("SubscriptionAbsentOrGold", """{"detail": {"tier": [{"exists": false}, "gold"]}}"""),
    ];

    // (detail-type, resources, detail, delivered?)
    private static readonly (string DetailType, string[] Resources, string Detail, bool Want)[] Cases =
    [
        ("SubscriptionResources", [Arn], "{}", true),
        ("SubscriptionResources", [], "{}", false),
        ("SubscriptionEitherField", [], """{"tier": "silver"}""", true),
        ("SubscriptionEitherField", [], """{"plan": "monthly"}""", true),
        ("SubscriptionEitherField", [], """{"tier": "silver", "plan": "monthly"}""", true),
        ("SubscriptionEitherField", [], """{"seats": 3}""", false),
        ("SubscriptionAbsentOrGold", [], """{"seats": 3}""", true),
        ("SubscriptionAbsentOrGold", [], """{"tier": "gold"}""", true),
        ("SubscriptionAbsentOrGold", [], """{"tier": "silver"}""", false),
    ];

    /// <summary>
    /// A rule with `exists: true` on resources delivers only events put with a resource, one with
    /// `exists: true` in an `$or` branch delivers when either field is present, and `exists: false`
    /// beside a value delivers a missing field or that value; TestEventPattern agrees.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events.exists-matches-on-the-resources-field-inside-or-and-beside-a-value-alternative")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    [KnownFidelityGap(FidelityGap.EmulatorBudget, "the check polls until time_left() - 60 s, which is already past under the runner's 60-second emulator budget, so it gives up before its first receive")]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;

        var (bus, url) = await EventsDetailTypeRoutes.Setup(ctx, Check, "exmatch", Patterns.Select(p => (p.DetailType, Parse(p.Fragment))));

        var cases = Cases.Select((c, i) =>
        {
            var id = "c" + i.ToString(CultureInfo.InvariantCulture);
            var detail = Parse(c.Detail);
            detail["case"] = id;
            return (Case: id, c.DetailType, c.Resources, Detail: detail, c.Want);
        }).ToList();
        var entries = cases.Select(c => new PutEventsRequestEntry
        {
            Source = Source,
            DetailType = c.DetailType,
            Detail = Dumps(c.Detail),
            EventBusName = bus,
            Resources = c.Resources.Length > 0 ? [.. c.Resources] : null,
        }).ToList();
        var put = await events.PutEventsAsync(new PutEventsRequest { Entries = entries });
        Ensure(put.FailedEntryCount == 0, $"PutEvents refused entries: {EntriesRepr(put)}");

        var wanted = cases.Where(c => c.Want).Select(c => c.Case).ToHashSet();
        var got = await EventsDetailTypeRoutes.Collect(ctx, url, wanted);
        var wrong = cases
            .Where(c => got.Contains(c.Case) != c.Want)
            .Select(c => new Dictionary<string, object?>
            {
                ["rule"] = c.DetailType,
                ["resources"] = c.Resources.Length,
                ["detail"] = c.Detail,
                ["delivered"] = got.Contains(c.Case),
                ["expected"] = c.Want,
            })
            .ToList();
        Ensure(wrong.Count == 0, $"exists deliveries that differ from field presence: {Repr(wrong)}");

        var disagree = new List<Dictionary<string, object?>>();
        foreach (var c in cases)
        {
            var @event = Dumps(new JsonObject
            {
                ["id"] = "9a8b7c6d-5e4f-4a3b-8c2d-1e0f9a8b7c6d",
                ["version"] = "0",
                ["detail-type"] = c.DetailType,
                ["source"] = Source,
                ["account"] = ctx.Account,
                ["time"] = "2025-12-01T02:03:04Z",
                ["region"] = ctx.Region,
                ["resources"] = new JsonArray([.. c.Resources.Select(r => (JsonNode?)JsonValue.Create(r))]),
                ["detail"] = c.Detail.DeepClone(),
            });
            var pattern = Patterns.Single(p => p.DetailType == c.DetailType).Fragment;
            var result = await events.TestEventPatternAsync(new TestEventPatternRequest { EventPattern = pattern, Event = @event });
            if (result.Result != c.Want)
            {
                disagree.Add(new() { ["rule"] = c.DetailType, ["resources"] = c.Resources.Length, ["detail"] = c.Detail, ["result"] = result.Result });
            }
        }

        Ensure(disagree.Count == 0, $"TestEventPattern differs from what the rules delivered: {Repr(disagree)}");
    }
}
