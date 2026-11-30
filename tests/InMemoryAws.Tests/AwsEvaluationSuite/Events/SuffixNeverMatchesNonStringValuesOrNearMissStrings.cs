// Translated from behavioral/events/check_suffix_never_matches_non_string_values_or_near_miss_strings.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.suffix-never-matches-non-string-values-or-near-miss-strings</summary>
[Category("AwsEvaluationSuite")]
public sealed class SuffixNeverMatchesNonStringValuesOrNearMissStrings
{
    private const string Check = "suffix-never-matches-non-string-values-or-near-miss-strings";
    private const string Source = "sim2real.batchjobs";

    // detail-type routed to the rule for each suffix operand at detail.code.
    private static readonly (string DetailType, string Operand)[] Operands =
    [
        ("JobEndsZero", "0"),
        ("JobEndsFive", "5"),
        ("JobEndsUe", "ue"),
        ("JobEndsLl", "ll"),
        ("JobEndsXZero", "x0"),
        ("JobEndsLog", ".log"),
    ];

    // (detail-type, non-string value at detail.code, its string twin that the same rule delivers), as JSON text
    private static readonly (string DetailType, string Value, string Twin)[] NonStrings =
    [
        ("JobEndsZero", "10", "\"10\""),
        ("JobEndsFive", "-2.5", "\"-2.5\""),
        ("JobEndsUe", "true", "\"true\""),
        ("JobEndsLl", "null", "\"null\""),
        ("JobEndsZero", "[10, 20]", "[\"10\", \"20\"]"),
        ("JobEndsXZero", "{\"v\": \"x0\"}", "\"x0\""),
    ];

    // String values that end close to, but not exactly with, ".log"; the twin "app.log" is delivered.
    private static readonly string[] NearMisses = ["app.log ", "app.lo", "log", "app.log\n", "app.logs"];

    private static JsonObject Pattern(string operand) => new()
    {
        ["detail"] = new JsonObject { ["code"] = new JsonArray(new JsonObject { ["suffix"] = operand }) },
    };

    private static string OperandOf(string detailType) => Operands.Single(o => o.DetailType == detailType).Operand;

    /// <summary>
    /// A `suffix` rule compares strings only: it never delivers an event whose value is a number,
    /// boolean, null, numeric array or an object, even one holding a string that ends with the operand,
    /// nor a near-miss string, while it delivers each one's string twin; TestEventPattern agrees.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events.suffix-never-matches-non-string-values-or-near-miss-strings")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    [KnownFidelityGap(FidelityGap.EmulatorBudget, "the check polls until time_left() - 60 s, which is already past under the runner's 60-second emulator budget, so it gives up before its first receive")]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;

        var (bus, url) = await EventsDetailTypeRoutes.Setup(ctx, Check, "sufneg", Operands.Select(o => (o.DetailType, Pattern(o.Operand))));

        var rows = new List<(string DetailType, string Value, bool Want)>();
        rows.AddRange(NonStrings.Select(n => (n.DetailType, n.Twin, true)));
        rows.Add(("JobEndsLog", Dumps(JsonValue.Create("app.log")), true));
        rows.AddRange(NonStrings.Select(n => (n.DetailType, n.Value, false)));
        rows.AddRange(NearMisses.Select(v => ("JobEndsLog", Dumps(JsonValue.Create(v)), false)));
        var cases = rows.Select((r, i) =>
        {
            var id = "c" + i.ToString(CultureInfo.InvariantCulture);
            var detail = new JsonObject { ["case"] = id, ["code"] = JsonNode.Parse(r.Value) };
            return (Case: id, r.DetailType, Detail: detail, r.Want);
        }).ToList();
        var entries = cases.Select(c => new PutEventsRequestEntry { Source = Source, DetailType = c.DetailType, Detail = Dumps(c.Detail), EventBusName = bus }).ToList();
        for (var start = 0; start < entries.Count; start += 10)
        {
            var put = await events.PutEventsAsync(new PutEventsRequest { Entries = entries.GetRange(start, Math.Min(10, entries.Count - start)) });
            Ensure(put.FailedEntryCount == 0, $"PutEvents refused entries: {EntriesRepr(put)}");
        }

        var twins = cases.Where(c => c.Want).Select(c => c.Case).ToHashSet();
        var got = await EventsDetailTypeRoutes.Collect(ctx, url, twins, "the string twins never arrived");
        var matched = cases
            .Where(c => !c.Want && got.Contains(c.Case))
            .Select(c => new Dictionary<string, object?> { ["suffix"] = OperandOf(c.DetailType), ["value"] = c.Detail["code"] })
            .ToList();
        Ensure(matched.Count == 0, $"suffix rules delivered a non-string or near-miss value: {Repr(matched)}");

        var disagree = new List<Dictionary<string, object?>>();
        foreach (var c in cases)
        {
            var @event = Dumps(new JsonObject
            {
                ["id"] = "4e5f6071-8293-4a4b-b5c6-d7e8f9012345",
                ["version"] = "0",
                ["detail-type"] = c.DetailType,
                ["source"] = Source,
                ["account"] = ctx.Account,
                ["time"] = "2025-02-14T15:16:17Z",
                ["region"] = ctx.Region,
                ["resources"] = new JsonArray(),
                ["detail"] = c.Detail.DeepClone(),
            });
            var result = await events.TestEventPatternAsync(new TestEventPatternRequest { EventPattern = Dumps(Pattern(OperandOf(c.DetailType))), Event = @event });
            if (result.Result != c.Want)
            {
                disagree.Add(new() { ["suffix"] = OperandOf(c.DetailType), ["value"] = c.Detail["code"], ["result"] = result.Result });
            }
        }

        Ensure(disagree.Count == 0, $"TestEventPattern differs from what the rules delivered: {Repr(disagree)}");
    }
}
