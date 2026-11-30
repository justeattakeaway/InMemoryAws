// Translated from behavioral/events/check_anything_but_excludes_only_values_of_its_operand_type.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.anything-but-excludes-only-values-of-its-operand-type</summary>
[Category("AwsEvaluationSuite")]
public sealed class AnythingButExcludesOnlyValuesOfItsOperandType
{
    private const string Check = "anything-but-excludes-only-values-of-its-operand-type";
    private const string Source = "sim2real.climate";

    // Each rule judges only its own detail-type, so one queue tells the verdicts apart.
    private static readonly (string DetailType, string Fragment)[] Patterns =
    [
        ("ReadingStringOperand", """{"detail": {"level": [{"anything-but": "7"}]}}"""),
        ("ReadingNumberOperand", """{"detail": {"level": [{"anything-but": 7}]}}"""),
    ];

    // (detail-type, JSON text at detail.level or null to leave it out, delivered?)
    private static readonly (string DetailType, string? Level, bool Want)[] Cases =
    [
        ("ReadingStringOperand", null, false),
        ("ReadingStringOperand", "\"7\"", false),
        ("ReadingStringOperand", "\"8\"", true),
        ("ReadingStringOperand", "7", true),
        ("ReadingStringOperand", "null", true),
        ("ReadingStringOperand", "true", true),
        ("ReadingStringOperand", "[\"7\"]", false),
        ("ReadingStringOperand", "[\"7\", \"9\"]", true),
        ("ReadingNumberOperand", null, false),
        ("ReadingNumberOperand", "7", false),
        ("ReadingNumberOperand", "7.0", false),
        ("ReadingNumberOperand", "7.00", false),
        ("ReadingNumberOperand", "7e0", false),
        ("ReadingNumberOperand", "0.7e1", false),
        ("ReadingNumberOperand", "70e-1", false),
        ("ReadingNumberOperand", "8", true),
        ("ReadingNumberOperand", "\"7\"", true),
        ("ReadingNumberOperand", "null", true),
        ("ReadingNumberOperand", "[7, 7]", false),
        ("ReadingNumberOperand", "[7, 8]", true),
    ];

    private static string DetailText(string @case, string? level) =>
        level is null
            ? "{\"case\": \"" + @case + "\", \"unit\": \"C\"}"
            : "{\"case\": \"" + @case + "\", \"level\": " + level + "}";

    private static string EventText(FidelityContext ctx, string detailType, string detail)
    {
        var head = Dumps(new JsonObject
        {
            ["id"] = "6f2e9a41-0c3d-4b8e-a1f7-2d5c8e9b0a13",
            ["version"] = "0",
            ["detail-type"] = detailType,
            ["source"] = Source,
            ["account"] = ctx.Account,
            ["time"] = "2025-06-07T08:09:10Z",
            ["region"] = ctx.Region,
            ["resources"] = new JsonArray(),
        });
        return head[..^1] + ", \"detail\": " + detail + "}";
    }

    /// <summary>
    /// A rule with a string `anything-but` operand delivers every event but those carrying that
    /// string, and one with a numeric operand every event but those carrying that number in any JSON
    /// notation; other types, and arrays holding another value, are delivered, a missing field never.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events.anything-but-excludes-only-values-of-its-operand-type")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    [KnownFidelityGap(FidelityGap.EmulatorBudget, "the check polls until time_left() - 60 s, which is already past under the runner's 60-second emulator budget, so it gives up before its first receive")]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;

        var (bus, url) = await EventsDetailTypeRoutes.Setup(ctx, Check, "abut", Patterns.Select(p => (p.DetailType, Parse(p.Fragment))));

        var cases = Cases
            .Select((c, i) => "c" + i.ToString(CultureInfo.InvariantCulture) is var id ? (Case: id, c.DetailType, Text: DetailText(id, c.Level), c.Want) : default)
            .ToList();
        var entries = cases.Select(c => new PutEventsRequestEntry { Source = Source, DetailType = c.DetailType, Detail = c.Text, EventBusName = bus }).ToList();
        for (var start = 0; start < entries.Count; start += 10)
        {
            var put = await events.PutEventsAsync(new PutEventsRequest { Entries = entries.GetRange(start, Math.Min(10, entries.Count - start)) });
            Ensure(put.FailedEntryCount == 0, $"PutEvents refused entries: {EntriesRepr(put)}");
        }

        var wanted = cases.Where(c => c.Want).Select(c => c.Case).ToHashSet();
        var got = await EventsDetailTypeRoutes.Collect(ctx, url, wanted);
        var wrong = cases
            .Where(c => got.Contains(c.Case) != c.Want)
            .Select(c => new Dictionary<string, object?> { ["rule"] = c.DetailType, ["detail"] = c.Text, ["delivered"] = got.Contains(c.Case), ["expected"] = c.Want })
            .ToList();
        Ensure(wrong.Count == 0, $"anything-but deliveries that differ from the type-exact exclusion: {Repr(wrong)}");

        var disagree = new List<Dictionary<string, object?>>();
        foreach (var c in cases)
        {
            var pattern = Patterns.Single(p => p.DetailType == c.DetailType).Fragment;
            var result = await events.TestEventPatternAsync(new TestEventPatternRequest { EventPattern = pattern, Event = EventText(ctx, c.DetailType, c.Text) });
            if (result.Result != c.Want)
            {
                disagree.Add(new() { ["pattern"] = pattern, ["detail"] = c.Text, ["result"] = result.Result });
            }
        }

        Ensure(disagree.Count == 0, $"TestEventPattern differs from what the rules delivered: {Repr(disagree)}");
    }
}
