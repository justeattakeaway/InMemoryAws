// Translated from behavioral/events/check_test_event_pattern_anything_but_on_envelope_fields_and_any_escaping_resource.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.test-event-pattern-anything-but-on-envelope-fields-and-any-escaping-resource</summary>
[Category("AwsEvaluationSuite")]
public sealed class TestEventPatternAnythingButOnEnvelopeFieldsAndAnyEscapingResource
{
    private const string First = "arn:aws:sns:us-east-1:111122223333:alerts";
    private const string Second = "arn:aws:sns:us-east-1:111122223333:digest";

    /// <summary>
    /// `anything-but` on a scalar envelope field is the negation of the positive matcher on the same
    /// event; on `resources` it matches when any element alone escapes, so never an empty list.
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events.test-event-pattern-anything-but-on-envelope-fields-and-any-escaping-resource")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ev = ctx.Events;
        var @base = Envelope(ctx);
        var otherRegion = ctx.Region != "eu-west-1" ? "eu-west-1" : "eu-west-2";
        var onlyFirst = Envelope(ctx, [First]);
        var noResources = Envelope(ctx, []);
        var cases = new (string Field, JsonNode? Operand, JsonObject Event, bool Want)[]
        {
            ("source", new JsonArray("example.notices"), @base, false),
            ("source", new JsonArray("example.billing", "example.audit"), @base, true),
            ("source", "EXAMPLE.NOTICES", @base, true),
            ("detail-type", "Notice Issued", @base, false),
            ("detail-type", "Notice Revoked", @base, true),
            ("account", ctx.Account, @base, false),
            ("region", ctx.Region, @base, false),
            ("region", otherRegion, @base, true),
            ("id", @base["id"]!.GetValue<string>(), @base, false),
            ("version", "0", @base, false),
            ("version", 0, @base, true),
            ("resources", new JsonArray(First), @base, true),
            ("resources", new JsonArray(First, Second), @base, false),
            ("resources", new JsonArray(First), onlyFirst, false),
            ("resources", new JsonObject { ["prefix"] = "arn:aws:sns:" }, @base, false),
            ("resources", new JsonObject { ["suffix"] = ":alerts" }, @base, true),
            ("resources", "arn:aws:sns:us-east-1:111122223333:none", noResources, false),
        };

        async Task<bool?> Verdict(string field, JsonArray matchers, JsonObject @event) =>
            (await ev.TestEventPatternAsync(new TestEventPatternRequest
            {
                EventPattern = Dumps(new JsonObject { [field] = matchers }),
                Event = Dumps(@event),
            })).Result;

        var (broken, wrong) = (new List<object?>(), new List<object?>());
        foreach (var (field, operand, @event, want) in cases)
        {
            var excluded = await Verdict(field, [new JsonObject { ["anything-but"] = operand?.DeepClone() }], @event);
            bool? related;
            if (field == "resources")
            {
                var escapes = new List<bool?>();
                foreach (var r in @event["resources"]!.AsArray())
                {
                    var one = (JsonObject)@event.DeepClone();
                    one["resources"] = new JsonArray(r!.DeepClone());
                    escapes.Add(await Verdict(field, [new JsonObject { ["anything-but"] = operand?.DeepClone() }], one));
                }

                related = escapes.Any(e => e == true);
            }
            else
            {
                related = !await Verdict(field, Positive(operand), @event);
            }

            if (excluded != related)
            {
                broken.Add((field, operand, @event["resources"], excluded, related));
            }

            if (excluded != want)
            {
                wrong.Add((field, operand, @event["resources"], excluded, want));
            }
        }

        Ensure(
            broken.Count == 0,
            "(field, operand, resources, anything-but, related verdict) where anything-but is not the " +
            $"negated positive match on a scalar or the any-element escape on resources: {Repr(broken)}");
        Ensure(wrong.Count == 0, $"(field, operand, resources, got, expected) anything-but verdicts: {Repr(wrong)}");
    }

    private static JsonObject Envelope(FidelityContext ctx, string[]? resources = null) => new()
    {
        ["id"] = "e58b1f3d-2c07-4a9e-b6d4-71a0c5e2f938",
        ["version"] = "0",
        ["detail-type"] = "Notice Issued",
        ["source"] = "example.notices",
        ["account"] = ctx.Account,
        ["time"] = "2024-03-09T12:00:00Z",
        ["region"] = ctx.Region,
        ["resources"] = new JsonArray([.. (resources ?? [First, Second]).Select(r => (JsonNode?)r)]),
        ["detail"] = new JsonObject { ["level"] = "info" },
    };

    /// <summary>The matcher list that selects exactly what <c>anything-but</c> with <paramref name="operand"/> excludes.</summary>
    private static JsonArray Positive(JsonNode? operand) => operand is JsonArray list ? (JsonArray)list.DeepClone() : [operand?.DeepClone()];
}
