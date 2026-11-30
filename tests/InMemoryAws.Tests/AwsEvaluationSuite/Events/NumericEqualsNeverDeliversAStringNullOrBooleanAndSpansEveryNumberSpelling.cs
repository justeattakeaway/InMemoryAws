// Translated from behavioral/events/check_numeric_equals_never_delivers_a_string_null_or_boolean_and_spans_every_number_spelling.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.numeric-equals-never-delivers-a-string-null-or-boolean-and-spans-every-number-spelling</summary>
[Category("AwsEvaluationSuite")]
public sealed class NumericEqualsNeverDeliversAStringNullOrBooleanAndSpansEveryNumberSpelling
{
    private const string Check = "numeric-equals-never-delivers-a-string-null-or-boolean-and-spans-every-number-spelling";

    // case -> (raw JSON text of detail.n, expected verdict for numeric "=" 7). Numbers are compared
    // as doubles, so every spelling of seven matches; a string, null, boolean or object never does,
    // and an array matches when one numeric element does.
    private static readonly (string Case, string Text, bool Hit)[] Cases =
    [
        ("integer", "7", true),
        ("decimal", "7.0", true),
        ("exponent", "7e0", true),
        ("scaled-exponent", "0.7E1", true),
        ("negative-exponent", "70e-1", true),
        ("number-array", "[3, 7]", true),
        ("next-double-up", "7.000000000000001", false),
        ("string", "\"7\"", false),
        ("string-array", "[\"7\"]", false),
        ("null", "null", false),
        ("boolean", "true", false),
        ("object", "{\"n\": 7}", false),
    ];

    /// <summary>The detail object as raw JSON, so each number keeps the spelling under test.</summary>
    private static string DetailText(string @case) =>
        "{\"case\": \"" + @case + "\", \"n\": " + Cases.Single(c => c.Case == @case).Text + "}";

    /// <summary>
    /// numeric "=" 7 delivers every JSON spelling of seven (7.0, 7e0, 0.7E1, an array holding 7)
    /// and never a string "7", null, boolean, object or the next double above seven.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events.numeric-equals-never-delivers-a-string-null-or-boolean-and-spans-every-number-spelling")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;

        var sink = await EventsSingleRuleSink.Create(ctx, Check, "sim2real-numtype-");
        var source = sink.Source;
        var pattern = Dumps(new JsonObject
        {
            ["source"] = new JsonArray(source),
            ["detail"] = new JsonObject { ["n"] = new JsonArray(new JsonObject { ["numeric"] = new JsonArray("=", 7) }) },
        });
        var ruleArn = await EventsSingleRuleSink.PutRule(ctx, sink, Check, pattern);
        await EventsSingleRuleSink.Target(ctx, sink, ruleArn);

        var want = Cases.Where(c => c.Hit).Select(c => c.Case).ToHashSet();
        var tepHits = new HashSet<string>();
        foreach (var (@case, _, _) in Cases)
        {
            var head = Dumps(new JsonObject
            {
                ["id"] = "2f0c6a43-8d1e-4b5a-9c7f-3e4d5a6b7c8d",
                ["detail-type"] = "NumericProbe",
                ["source"] = source,
                ["account"] = ctx.Account,
                ["time"] = "2024-03-01T12:00:00Z",
                ["region"] = ctx.Region,
                ["resources"] = new JsonArray(),
            });
            var @event = head[..^1] + ", \"detail\": " + DetailText(@case) + "}";
            if ((await events.TestEventPatternAsync(new TestEventPatternRequest { EventPattern = pattern, Event = @event })).Result == true)
            {
                tepHits.Add(@case);
            }
        }

        Ensure(tepHits.SetEquals(want), $"TestEventPattern matched {Repr(Sorted(tepHits))}, expected only {Repr(Sorted(want))}");

        // PutEvents takes at most 10 entries per call.
        var names = Cases.Select(c => c.Case).ToList();
        foreach (var batch in new[] { names[..6], names[6..] })
        {
            var sent = await events.PutEventsAsync(new PutEventsRequest
            {
                Entries = [.. batch.Select(c => new PutEventsRequestEntry { Source = source, DetailType = "NumericProbe", EventBusName = sink.Bus, Detail = DetailText(c) })],
            });
            Ensure(sent.FailedEntryCount == 0, $"PutEvents refused entries: {EntriesRepr(sent)}");
        }

        // The numeric cases are the positive control; after they arrive the queue is read for three
        // times their latency so a late delivery of a non-numeric case is caught.
        var seen = await EventsSingleRuleSink.Collect(ctx, sink, want, got => $"only {Repr(got)} of the numeric cases {Repr(Sorted(want))} arrived");

        var stray = Sorted(seen.Except(want));
        Ensure(stray.Count == 0, $"values other than the number seven were delivered: {Repr(stray)}");
        Ensure(seen.SetEquals(want), $"the queue received {Repr(Sorted(seen))}, expected {Repr(Sorted(want))}");
    }
}
