// Translated from behavioral/events/check_suffix_matches_any_array_element_any_listed_operand_and_the_whole_value.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.suffix-matches-any-array-element-any-listed-operand-and-the-whole-value</summary>
[Category("AwsEvaluationSuite")]
public sealed class SuffixMatchesAnyArrayElementAnyListedOperandAndTheWholeValue
{
    private const string Check = "suffix-matches-any-array-element-any-listed-operand-and-the-whole-value";

    // Each rule judges only its own detail-type, so one queue tells the verdicts apart.
    private static readonly (string DetailType, string Fragment)[] Patterns =
    [
        ("ExportSingle", """{"detail": {"file": [{"suffix": ".csv"}]}}"""),
        ("ExportEither", """{"detail": {"file": [{"suffix": ".csv"}, {"suffix": ".tsv"}]}}"""),
        ("ExportAccented", """{"detail": {"file": [{"suffix": "é.txt"}]}}"""),
        ("ExportSourceIgnoreCase", """{"source": [{"suffix": {"equals-ignore-case": ".LEDGER"}}]}"""),
    ];

    // (detail-type, detail, source, delivered?)
    private static readonly (string DetailType, string Detail, string Source, bool Want)[] Cases =
    [
        ("ExportSingle", """{"file": "q1/totals.csv"}""", "sim2real.ledger", true),
        ("ExportSingle", """{"file": ".csv"}""", "sim2real.ledger", true),
        ("ExportSingle", """{"file": ["a.json", "b.csv"]}""", "sim2real.ledger", true),
        ("ExportSingle", """{"file": ["a.json", "b.csv.gz"]}""", "sim2real.ledger", false),
        ("ExportSingle", """{"file": "r.CSV"}""", "sim2real.ledger", false),
        ("ExportEither", """{"file": "r.tsv"}""", "sim2real.ledger", true),
        ("ExportEither", """{"file": "r.csv"}""", "sim2real.ledger", true),
        ("ExportEither", """{"file": "r.psv"}""", "sim2real.ledger", false),
        ("ExportAccented", """{"file": "résumé.txt"}""", "sim2real.ledger", true),
        ("ExportAccented", """{"file": "resume.txt"}""", "sim2real.ledger", false),
        ("ExportSourceIgnoreCase", "{}", "sim2real.Ledger", true),
        ("ExportSourceIgnoreCase", "{}", "sim2real.ledgers", false),
    ];

    /// <summary>
    /// A `suffix` rule delivers an event when any array element ends with it, when any listed
    /// suffix fits, when the value is the suffix itself and on a multi-byte operand; plain suffix is
    /// case-sensitive, its equals-ignore-case form is not, and TestEventPattern agrees.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events.suffix-matches-any-array-element-any-listed-operand-and-the-whole-value")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    [KnownFidelityGap(FidelityGap.EmulatorBudget, "the check polls until time_left() - 60 s, which is already past under the runner's 60-second emulator budget, so it gives up before its first receive")]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;

        var (bus, url) = await EventsDetailTypeRoutes.Setup(ctx, Check, "suffix", Patterns.Select(p => (p.DetailType, Parse(p.Fragment))));

        var cases = Cases.Select((c, i) =>
        {
            var id = "c" + i.ToString(CultureInfo.InvariantCulture);
            var detail = Parse(c.Detail);
            detail["case"] = id;
            return (Case: id, c.DetailType, Detail: detail, c.Source, c.Want);
        }).ToList();
        var entries = cases.Select(c => new PutEventsRequestEntry { Source = c.Source, DetailType = c.DetailType, Detail = Dumps(c.Detail), EventBusName = bus }).ToList();
        for (var start = 0; start < entries.Count; start += 10)
        {
            var put = await events.PutEventsAsync(new PutEventsRequest { Entries = entries.GetRange(start, Math.Min(10, entries.Count - start)) });
            Ensure(put.FailedEntryCount == 0, $"PutEvents refused entries: {EntriesRepr(put)}");
        }

        var wanted = cases.Where(c => c.Want).Select(c => c.Case).ToHashSet();
        var got = await EventsDetailTypeRoutes.Collect(ctx, url, wanted);
        var wrong = cases
            .Where(c => got.Contains(c.Case) != c.Want)
            .Select(c => new Dictionary<string, object?>
            {
                ["rule"] = c.DetailType,
                ["detail"] = c.Detail,
                ["source"] = c.Source,
                ["delivered"] = got.Contains(c.Case),
                ["expected"] = c.Want,
            })
            .ToList();
        Ensure(wrong.Count == 0, $"suffix deliveries that differ from end-anchored matching: {Repr(wrong)}");

        var disagree = new List<Dictionary<string, object?>>();
        foreach (var c in cases)
        {
            var @event = Dumps(new JsonObject
            {
                ["id"] = "b3c4d5e6-f708-4192-a3b4-c5d6e7f80912",
                ["version"] = "0",
                ["detail-type"] = c.DetailType,
                ["source"] = c.Source,
                ["account"] = ctx.Account,
                ["time"] = "2025-09-10T11:12:13Z",
                ["region"] = ctx.Region,
                ["resources"] = new JsonArray(),
                ["detail"] = c.Detail.DeepClone(),
            });
            var pattern = Dumps(Parse(Patterns.Single(p => p.DetailType == c.DetailType).Fragment));
            var result = await events.TestEventPatternAsync(new TestEventPatternRequest { EventPattern = pattern, Event = @event });
            if (result.Result != c.Want)
            {
                disagree.Add(new() { ["rule"] = c.DetailType, ["detail"] = c.Detail, ["source"] = c.Source, ["result"] = result.Result });
            }
        }

        Ensure(disagree.Count == 0, $"TestEventPattern differs from what the rules delivered: {Repr(disagree)}");
    }
}
