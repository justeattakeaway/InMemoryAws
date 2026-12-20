// Translated from behavioral/events/check_test_event_pattern_anything_but_null_boolean_empty_and_unsupported_operands_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.test-event-pattern-anything-but-null-boolean-empty-and-unsupported-operands-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class TestEventPatternAnythingButNullBooleanEmptyAndUnsupportedOperandsRejected
{
    private const string Scalar = "Value of anything-but must be an array or single string/number value.";
    private const string ListType = "Inside anything but list, start|null|boolean is not supported.";

    // (operand, token the parser stops after, reason, whether the position line is repeated,
    //  the legal neighbour matcher, its verdict on the value "idle")
    private static readonly (string Operand, string Token, string Reason, bool Repeated, string Neighbour, bool Held)[] Refused =
    [
        ("null", "null", Scalar, false, """{"anything-but": "null"}""", true),
        ("true", "true", Scalar, false, """{"anything-but": "true"}""", true),
        ("[]", "[]", "Inside anything but list, either all values are number or string, " +
                     "mixed type is not supported", false, """{"anything-but": [""]}""", true),
        ("[null]", "[null", ListType, true, """{"anything-but": ["idle"]}""", false),
        ("[true]", "[true", ListType, true, """{"anything-but": ["true"]}""", true),
        ("{}", "{}", "Anything-But expression name not found", false,
         """{"anything-but": {"prefix": "id"}}""", false),
        ("""{"numeric": [">", 1]}""", """{"numeric": [""", "Unsupported anything-but pattern: numeric", false,
         """{"numeric": [">", 1]}""", false),
        ("""{"exists": true}""", """{"exists": true""", "Unsupported anything-but pattern: exists", false,
         """{"exists": true}""", true),
        ("""{"cidr": "10.0.0.0/8"}""", "{\"cidr\": \"", "Unsupported anything-but pattern: cidr", false,
         """{"cidr": "10.0.0.0/8"}""", false),
        ("""{"suffix": ""}""", "{\"suffix\": \"\"", "Null prefix/suffix not allowed", false,
         """{"anything-but": {"suffix": "le"}}""", false),
    ];

    // (operand, value of detail.state or a missing field, verdict): accepted operand neighbours.
    private static readonly (string Operand, string? State, bool Want)[] Accepted =
    [
        ("\"idle\"", "\"idle\"", false), ("\"idle\"", "\"busy\"", true), ("\"idle\"", "0", true), ("\"idle\"", null, false),
        ("5", "5", false), ("5", "5.0", false), ("5", "\"5\"", true), ("5", "6", true),
        ("""["idle", "busy"]""", "\"busy\"", false), ("""["idle", "busy"]""", "\"done\"", true),
        ("[5, 6]", "6", false), ("[5, 6]", "7", true),
        ("[\"\"]", "\"\"", false), ("[\"\"]", "\"idle\"", true),
        ("""{"prefix": "id"}""", "\"idle\"", false), ("""{"prefix": "id"}""", "\"busy\"", true),
    ];

    /// <summary>
    /// `anything-but` refuses a null, boolean or empty operand and a nested matcher it does not
    /// support, each with its parse position, while the legal neighbour of each evaluates and string,
    /// number, list and prefix operands give the negation of the positive match.
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events.test-event-pattern-anything-but-null-boolean-empty-and-unsupported-operands-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ev = ctx.Events;

        async Task<bool?> Verdict(JsonArray matchers, string? state) =>
            (await ev.TestEventPatternAsync(new TestEventPatternRequest
            {
                EventPattern = Dumps(new JsonObject { ["detail"] = new JsonObject { ["state"] = matchers } }),
                Event = Envelope(ctx, state),
            })).Result;

        var (wrong, notNegation) = (new List<object?>(), new List<object?>());
        foreach (var (operand, state, want) in Accepted)
        {
            var got = await Verdict([new JsonObject { ["anything-but"] = JsonNode.Parse(operand) }], state);
            object? shown = state is null ? "<missing>" : JsonNode.Parse(state);
            if (got != want)
            {
                wrong.Add((JsonNode.Parse(operand), shown, got));
            }

            if (state is not null && got == await Verdict(Positive(JsonNode.Parse(operand)), state))
            {
                notNegation.Add((JsonNode.Parse(operand), shown, got));
            }
        }

        Ensure(wrong.Count == 0, $"anything-but verdicts differing from (operand, value, got): {Repr(wrong)}");
        Ensure(notNegation.Count == 0, $"(operand, value, verdict) where anything-but equals the positive match: {Repr(notNegation)}");

        foreach (var (operand, token, reason, repeated, neighbour, held) in Refused)
        {
            var near = await Verdict([JsonNode.Parse(neighbour)], "\"idle\"");
            Ensure(
                near == held,
                $"neighbour {Repr(JsonNode.Parse(neighbour))} of refused anything-but {Repr(JsonNode.Parse(operand))} answered {Repr(near)} for " +
                $"'idle', expected {Repr(held)}");
            var body = Dumps(new JsonObject { ["detail"] = new JsonObject { ["state"] = new JsonArray(new JsonObject { ["anything-but"] = JsonNode.Parse(operand) }) } });
            var column = body.IndexOf(token, StringComparison.Ordinal) + token.Length + 1;
            var where = $"\n at [Source: (String)\"{body}\"; line: 1, column: {column}]";
            var tail = repeated ? where + where : where;
            var expected = ("InvalidEventPatternException", $"Event pattern is not valid. Reason: {reason}{tail}");
            var got = await Refusal(
                () => ev.TestEventPatternAsync(new TestEventPatternRequest { EventPattern = body, Event = Envelope(ctx, "\"idle\"") }),
                r => $"the call was expected to be refused but returned {r}");
            Ensure(got == expected, $"anything-but {Repr(JsonNode.Parse(operand))} answered {Repr(got)}, expected {Repr(expected)}");
        }
    }

    private static string Envelope(FidelityContext ctx, string? state) => Dumps(new JsonObject
    {
        ["id"] = "b3c2e9f1-7a64-4c0d-8e15-5d9a2f6b0c47",
        ["version"] = "0",
        ["detail-type"] = "Worker Changed",
        ["source"] = "example.workers",
        ["account"] = ctx.Account,
        ["time"] = "2024-03-09T12:00:00Z",
        ["region"] = ctx.Region,
        ["resources"] = new JsonArray(),
        ["detail"] = state is null ? new JsonObject() : new JsonObject { ["state"] = JsonNode.Parse(state) },
    });

    /// <summary>The matcher list selecting exactly what <c>anything-but</c> with <paramref name="operand"/> excludes.</summary>
    private static JsonArray Positive(JsonNode? operand) => operand is JsonArray list ? (JsonArray)list.DeepClone() : [operand];
}
