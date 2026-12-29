// Translated from behavioral/events/check_put_events_missing_members_report_source_then_detail_type_then_detail_ahead_of_malformed_detail_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsRoutedQueues;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.put-events-missing-members-report-source-then-detail-type-then-detail-ahead-of-malformed-detail-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutEventsMissingMembersReportSourceThenDetailTypeThenDetailAheadOfMalformedDetailRejected
{
    private const string TagKey = "purpose";
    private const string TagValue = "put-events-member-order";
    private const string Source = "app.member-order";

    private static readonly (string Code, string Message) Malformed = ("MalformedDetail", "Detail is malformed.");

    /// <summary>
    /// An entry missing several of Source, DetailType and Detail reports the first in that order, and
    /// a missing member outranks a malformed Detail; only the complete entries in the batch are routed.
    /// </summary>
    [Test]
    [DisplayName("events.put-events-missing-members-report-source-then-detail-type-then-detail-ahead-of-malformed-detail-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var (bus, busArn) = await NewBus(ctx, "sim2real-", TagValue, TagKey);
        var queue = await NewQueue(ctx, "sim2real-", TagValue, TagKey);
        var (rule, ruleArn) = await NewRule(
            ctx, bus, "sim2real-", Dumps(new JsonObject { ["account"] = new JsonArray(ctx.Account) }), TagValue, TagKey);
        await Point(ctx, bus, rule, ruleArn, queue, "sink", "PutTargets failed");

        PutEventsRequestEntry Entry(string? tag, string? source = null, string? detailType = null, string? detail = null) => new()
        {
            EventBusName = busArn,
            Source = source,
            DetailType = detailType,
            Detail = tag is null ? detail : Dumps(new JsonObject { ["tag"] = tag }),
        };

        // The rule may need a moment before it matches; the first complete entry is resent until seen.
        var seen = new List<string>();
        var latency = await EventsWarmUp.Resend(
            ctx,
            Entry("primer", Source, "o"),
            async () => seen.AddRange(await Marks(ctx, queue.Url)),
            () => seen.Contains("primer"),
            () => $"the primer never arrived in 120 s; saw {Repr(seen)}",
            first => $"the primer failed: {EventsFidelity.EntriesRepr(first)}");

        (PutEventsRequestEntry Entry, (string Code, string Message)? Want)[] cases =
        [
            (Entry("complete-a", Source, "o"), null),
            (Entry(null, Source, "o"), Required("Detail")),
            (Entry("no-type", Source), Required("DetailType")),
            (Entry(null, Source, "o", "{tag"), Malformed),
            (Entry(null, detailType: "o", detail: "{tag"), Required("Source")),
            (Entry(null, Source, detail: "{tag"), Required("DetailType")),
            (Entry("only-detail"), Required("Source")),
            (Entry(null, Source), Required("DetailType")),
            (Entry(null, detailType: "o"), Required("Source")),
            (Entry("complete-b", Source, "o"), null),
        ];
        var resp = await Put(ctx, [.. cases.Select(c => c.Entry)]);
        Ensure(resp.FailedEntryCount == 8, $"FailedEntryCount was {Repr(resp.FailedEntryCount)}, expected 8");
        Ensure(resp.Entries.Count == cases.Length, $"{resp.Entries.Count} results for {cases.Length} entries");
        for (var i = 0; i < cases.Length; i++)
        {
            var got = resp.Entries[i];
            if (cases[i].Want is { } want)
            {
                Ensure(
                    (got.ErrorCode, got.ErrorMessage) == want && got.EventId is null,
                    $"entry {i} returned {EntryText(got)}, expected {Repr(want)}");
            }
            else
            {
                Ensure(HasEventIdAlone(got), $"complete entry {i} returned {EntryText(got)}");
            }
        }

        var arrived = new List<string>();
        var waited = FidelityTime.StartNew();
        while (!(arrived.Contains("complete-a") && arrived.Contains("complete-b")))
        {
            Ensure(waited.Elapsed.TotalSeconds < 120, $"the complete entries never both arrived; saw {Repr(arrived)}");
            arrived.AddRange(await Marks(ctx, queue.Url));
        }

        var window = FidelityTime.StartNew();
        while (window.Elapsed.TotalSeconds < Math.Max(10.0, 3 * latency))
        {
            arrived.AddRange(await Marks(ctx, queue.Url));
        }

        // A late copy of the primer is a legal redelivery; any other tag came from a failed entry.
        Ensure(arrived.All(t => t is "complete-a" or "complete-b" or "primer"), $"the queue received {Repr(arrived)}");
    }

    private static (string Code, string Message) Required(string member) =>
        ("InvalidArgument", $"Parameter {member} is not valid. Reason: {member} is a required argument.");

    /// <summary>One short receive: delete each event and return the <c>tag</c> its detail carries.</summary>
    private static async Task<IEnumerable<string>> Marks(FidelityContext ctx, string url) =>
        (await Pull(ctx, url, 1)).Select(e => EventsFidelity.DetailString(e, "tag") ?? "<no tag>");
}
