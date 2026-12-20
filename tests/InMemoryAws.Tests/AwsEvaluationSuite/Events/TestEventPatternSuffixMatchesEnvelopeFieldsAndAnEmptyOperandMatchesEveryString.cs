// Translated from behavioral/events/check_test_event_pattern_suffix_matches_envelope_fields_and_an_empty_operand_matches_every_string.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json;
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.test-event-pattern-suffix-matches-envelope-fields-and-an-empty-operand-matches-every-string</summary>
[Category("AwsEvaluationSuite")]
public sealed class TestEventPatternSuffixMatchesEnvelopeFieldsAndAnEmptyOperandMatchesEveryString
{
    private static readonly string[] DefaultResources = ["arn:aws:sqs:us-east-1:111122223333:intake", "arn:aws:sqs:us-east-1:111122223333:outbox"];

    /// <summary>
    /// `suffix` gives the same verdict as the wildcard `*` followed by its operand, on each envelope
    /// field and any element of `resources`; an empty operand matches every string, never a number,
    /// null or absent field.
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events.test-event-pattern-suffix-matches-envelope-fields-and-an-empty-operand-matches-every-string")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ev = ctx.Events;
        var @base = Envelope(ctx);
        var cases = new (string[] Path, string Operand, JsonObject Event, bool Want)[]
        {
            (["source"], ".logistics", @base, true),
            (["source"], ".Logistics", @base, false),
            (["detail-type"], " Scanned", @base, true),
            (["region"], ctx.Region[^3..], @base, true),
            (["account"], ctx.Account[^4..], @base, true),
            (["time"], ":00Z", @base, true),
            (["id"], "5a28", @base, true),
            (["version"], "0", @base, true),
            (["resources"], ":outbox", @base, true),
            (["resources"], ":intake", @base, true),
            (["resources"], ":archive", @base, false),
            (["resources"], "x", Envelope(ctx, resources: []), false),
            (["detail", "label"], "", Envelope(ctx, label: "\"fragile\""), true),
            (["detail", "label"], "", Envelope(ctx, label: "\"\""), true),
            (["detail", "label"], "", Envelope(ctx, label: "[\"\", 4]"), true),
            (["detail", "label"], "", Envelope(ctx, label: "4"), false),
            (["detail", "label"], "", Envelope(ctx, label: "null"), false),
            (["detail", "label"], "", Envelope(ctx), false),
        };

        async Task<bool?> Verdict(string[] path, JsonObject matcher, JsonObject @event) =>
            (await ev.TestEventPatternAsync(new TestEventPatternRequest { EventPattern = Dumps(Nest(path, new JsonArray(matcher))), Event = Dumps(@event) })).Result;

        var (unequal, wrong) = (new List<object?>(), new List<object?>());
        foreach (var (path, operand, @event, want) in cases)
        {
            var bySuffix = await Verdict(path, new JsonObject { ["suffix"] = operand }, @event);
            var byWildcard = await Verdict(path, new JsonObject { ["wildcard"] = "*" + operand }, @event);
            JsonNode? value = @event;
            foreach (var key in path)
            {
                value = value is JsonObject o ? o[key] : null;
            }

            var shownPath = new JsonArray([.. path.Select(p => (JsonNode?)p)]);
            if (bySuffix != byWildcard)
            {
                unequal.Add((shownPath, operand, value, bySuffix, byWildcard));
            }

            if (bySuffix != want || want != Ends(value, operand))
            {
                wrong.Add((shownPath, operand, value, bySuffix, want));
            }
        }

        Ensure(
            unequal.Count == 0,
            "(field, operand, value, suffix, wildcard) where suffix and the leading-star wildcard " +
            $"disagree: {Repr(unequal)}");
        Ensure(wrong.Count == 0, $"(field, operand, value, got, expected) suffix verdicts: {Repr(wrong)}");
    }

    /// <summary><paramref name="label"/> is detail.label as JSON; <see langword="null"/> leaves it out.</summary>
    private static JsonObject Envelope(FidelityContext ctx, string[]? resources = null, string? label = null) => new()
    {
        ["id"] = "4a7d2c90-e1b3-4f65-8d0a-c3e9b17f5a28",
        ["version"] = "0",
        ["detail-type"] = "Parcel Scanned",
        ["source"] = "example.logistics",
        ["account"] = ctx.Account,
        ["time"] = "2024-03-09T12:00:00Z",
        ["region"] = ctx.Region,
        ["resources"] = new JsonArray([.. (resources ?? DefaultResources).Select(r => (JsonNode?)r)]),
        ["detail"] = label is null ? new JsonObject() : new JsonObject { ["label"] = JsonNode.Parse(label) },
    };

    /// <summary>The pattern that applies <paramref name="matchers"/> at the field <paramref name="path"/> names.</summary>
    private static JsonNode Nest(string[] path, JsonNode matchers)
    {
        var pattern = matchers;
        foreach (var key in Enumerable.Reverse(path))
        {
            pattern = new JsonObject { [key] = pattern };
        }

        return pattern;
    }

    /// <summary>Whether a string at <paramref name="value"/>, or a string element of it, ends with <paramref name="operand"/>.</summary>
    private static bool Ends(JsonNode? value, string operand)
    {
        IEnumerable<JsonNode?> items = value is JsonArray a ? a : new[] { value };
        return items.Any(v => v is JsonValue s && s.GetValueKind() == JsonValueKind.String && s.GetValue<string>().EndsWith(operand, StringComparison.Ordinal));
    }
}
