// Translated from behavioral/events/check_wildcard_never_delivers_a_number_null_or_boolean_only_string_values.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.wildcard-never-delivers-a-number-null-or-boolean-only-string-values</summary>
[Category("AwsEvaluationSuite")]
public sealed class WildcardNeverDeliversANumberNullOrBooleanOnlyStringValues
{
    private const string Check = "wildcard-never-delivers-a-number-null-or-boolean-only-string-values";

    // case -> (value of detail.v, expected verdict for the glob "1*"); a null value leaves the field
    // out. The glob compares string values only; an array matches when one of its string elements does.
    private static readonly (string Case, string? Value, bool Hit)[] Cases =
    [
        ("string", "\"15\"", true),
        ("string-array", """[15, "19"]""", true),
        ("integer", "15", false),
        ("decimal", "1.5", false),
        ("number-array", "[15, 1.5]", false),
        ("null", "null", false),
        ("boolean", "true", false),
        ("object", """{"x": "15"}""", false),
        ("absent", null, false),
        ("string-no-lead", "\"x1\"", false),
    ];

    /// <summary>
    /// A wildcard operand matches string values only: a number, null, boolean or object at the
    /// field is never delivered, while a string, or an array holding one, that the glob spans is.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events.wildcard-never-delivers-a-number-null-or-boolean-only-string-values")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var sink = await EventsSingleRuleSink.Create(ctx, Check, "sim2real-wctype-");
        var source = sink.Source;
        var pattern = Dumps(new JsonObject
        {
            ["source"] = new JsonArray(source),
            ["detail"] = new JsonObject { ["v"] = new JsonArray(new JsonObject { ["wildcard"] = "1*" }) },
        });
        var ruleArn = await EventsSingleRuleSink.PutRule(ctx, sink, Check, pattern);
        await EventsSingleRuleSink.Target(ctx, sink, ruleArn);

        var want = Cases.Where(c => c.Hit).Select(c => c.Case).ToHashSet();
        var tepHits = new HashSet<string>();
        foreach (var (@case, _, _) in Cases)
        {
            var @event = new JsonObject
            {
                ["id"] = "1d5b0c77-4c38-4f0e-9d2e-6c1f2a0e3b11",
                ["detail-type"] = "TypeProbe",
                ["source"] = source,
                ["account"] = ctx.Account,
                ["time"] = "2024-03-01T12:00:00Z",
                ["region"] = ctx.Region,
                ["resources"] = new JsonArray(),
                ["detail"] = Detail(@case),
            };
            if ((await events.TestEventPatternAsync(new TestEventPatternRequest { EventPattern = pattern, Event = Dumps(@event) })).Result == true)
            {
                tepHits.Add(@case);
            }
        }

        Ensure(tepHits.SetEquals(want), $"TestEventPattern matched {Repr(Sorted(tepHits))}, expected only {Repr(Sorted(want))}");

        var sent = await events.PutEventsAsync(new PutEventsRequest
        {
            Entries = [.. Cases.Select(c => new PutEventsRequestEntry { Source = source, DetailType = "TypeProbe", EventBusName = sink.Bus, Detail = Dumps(Detail(c.Case)) })],
        });
        Ensure(sent.FailedEntryCount == 0, $"PutEvents refused entries: {EntriesRepr(sent)}");

        // The string cases are the positive control; after they arrive the queue is read for three
        // times their latency so a late delivery of a non-string case is caught.
        var seen = await EventsSingleRuleSink.Collect(ctx, sink, want, got => $"only {Repr(got)} of the string cases {Repr(Sorted(want))} arrived");

        var stray = Sorted(seen.Except(want));
        Ensure(stray.Count == 0, $"non-string values were delivered by a wildcard rule: {Repr(stray)}");
        Ensure(seen.SetEquals(want), $"the queue received {Repr(Sorted(seen))}, expected {Repr(Sorted(want))}");
    }

    private static JsonObject Detail(string @case)
    {
        var value = Cases.First(c => c.Case == @case).Value;
        return value is null ? new JsonObject { ["case"] = @case } : new JsonObject { ["case"] = @case, ["v"] = JsonNode.Parse(value) };
    }
}
