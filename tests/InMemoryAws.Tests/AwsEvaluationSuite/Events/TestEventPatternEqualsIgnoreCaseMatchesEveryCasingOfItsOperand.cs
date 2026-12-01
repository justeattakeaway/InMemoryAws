// Translated from behavioral/events/check_test_event_pattern_equals_ignore_case_matches_every_casing_of_its_operand.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.test-event-pattern-equals-ignore-case-matches-every-casing-of-its-operand</summary>
[Category("AwsEvaluationSuite")]
public sealed class TestEventPatternEqualsIgnoreCaseMatchesEveryCasingOfItsOperand
{
    private const string Operand = "Shipped-Partial";

    /// <summary>
    /// `equals-ignore-case` matches every casing of its operand on a top-level and a nested field,
    /// while the plain string operand matches only the exact casing and a longer value matches neither.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events.test-event-pattern-equals-ignore-case-matches-every-casing-of-its-operand")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var lower = Operand.ToLowerInvariant();
        var upper = Operand.ToUpperInvariant();
        string[] casings = [Operand, lower, upper, SwapCase(Operand)];
        Ensure(casings.Distinct().Count() == 4, $"setup: casings must be distinct, got {Repr(casings)}");

        var ignoreCase = new JsonObject { ["detail"] = new JsonObject { ["status"] = new JsonArray(new JsonObject { ["equals-ignore-case"] = lower }) } };
        var got = new Dictionary<string, bool>();
        foreach (var c in casings)
        {
            got[c] = await Verdict(ctx, ignoreCase, new JsonObject { ["status"] = c });
        }

        Ensure(got.Values.All(v => v), $"equals-ignore-case must match every casing, got {Repr(got)}");

        var top = new JsonObject { ["detail-type"] = new JsonArray(new JsonObject { ["equals-ignore-case"] = "order " + upper }) };
        var gotTop = await Verdict(ctx, top, new JsonObject { ["status"] = "x" }, detailType: "Order " + Operand);
        Ensure(gotTop, $"equals-ignore-case on detail-type gave {Repr(gotTop)}, expected True");

        // Legal neighbour: the exact-string operand matches only its own casing.
        var exact = new JsonObject { ["detail"] = new JsonObject { ["status"] = new JsonArray(lower) } };
        var gotExact = new Dictionary<string, bool>();
        foreach (var c in casings)
        {
            gotExact[c] = await Verdict(ctx, exact, new JsonObject { ["status"] = c });
        }

        var wantExact = casings.ToDictionary(c => c, c => c == lower);
        Ensure(
            casings.All(c => gotExact[c] == wantExact[c]),
            $"the plain string operand must match only {Repr(lower)}, got {Repr(gotExact)}");

        var longer = upper + "X";
        var gotLonger = await Verdict(ctx, ignoreCase, new JsonObject { ["status"] = longer });
        Ensure(!gotLonger, $"equals-ignore-case matched the longer value {Repr(longer)}");
        var gotArray = await Verdict(ctx, ignoreCase, new JsonObject { ["status"] = new JsonArray("pending", upper) });
        Ensure(gotArray, $"an array holding one casing gave {Repr(gotArray)}, expected True");
    }

    private static string SwapCase(string s) =>
        string.Concat(s.Select(ch => char.IsUpper(ch) ? char.ToLowerInvariant(ch) : char.ToUpperInvariant(ch)));

    /// <summary>TestEventPattern's Result for one event carrying `detail` and `detail_type`.</summary>
    private static Task<bool> Verdict(FidelityContext ctx, JsonObject pattern, JsonObject detail, string detailType = "Order Update") =>
        EventsFidelity.Verdict(ctx, pattern, new JsonObject
        {
            ["id"] = "7a6b5c4d-3e2f-4a1b-8c9d-0e1f2a3b4c5d",
            ["source"] = "example.orders",
            ["detail-type"] = detailType,
            ["account"] = "111122223333",
            ["region"] = "us-west-2",
            ["time"] = "2024-07-08T09:10:11Z",
            ["resources"] = new JsonArray(),
            ["detail"] = detail,
        });
}
