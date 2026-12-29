// Translated from behavioral/events/check_put_events_entries_without_source_detail_type_or_detail_fail_each_entry_not_the_request_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Net;
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsRoutedQueues;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.put-events-entries-without-source-detail-type-or-detail-fail-each-entry-not-the-request-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutEventsEntriesWithoutSourceDetailTypeOrDetailFailEachEntryNotTheRequestRejected
{
    private const string TagKey = "purpose";
    private const string TagValue = "put-events-bare-entries";

    private static readonly (string? Code, string? Message, bool HasId) SourceMissing =
        ("InvalidArgument", "Parameter Source is not valid. Reason: Source is a required argument.", false);

    /// <summary>
    /// Entries carrying none of Source, DetailType and Detail fail one by one with HTTP 200, never as
    /// a refused request, and none reaches a rule matching every event while a valid sibling does.
    /// </summary>
    [Test]
    [DisplayName("events.put-events-entries-without-source-detail-type-or-detail-fail-each-entry-not-the-request-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var (bus, busArn) = await NewBus(ctx, "sim2real-", TagValue, TagKey);
        var queue = await NewQueue(ctx, "sim2real-", TagValue, TagKey);

        // Every event on this bus carries the caller's account, so the rule matches all of them.
        var (rule, ruleArn) = await NewRule(
            ctx, bus, "sim2real-", Dumps(new JsonObject { ["account"] = new JsonArray(ctx.Account) }), TagValue, TagKey);
        await Point(ctx, bus, rule, ruleArn, queue, "q", "PutTargets failed");

        PutEventsRequestEntry Valid(string mark) => new()
        {
            EventBusName = busArn, Source = "app.bare-entries", DetailType = "bare", Detail = Dumps(new JsonObject { ["mark"] = mark }),
        };

        // A new rule may take a moment to match; resend the warm-up until one copy arrives.
        var seen = new List<string>();
        var latency = await EventsWarmUp.Resend(
            ctx,
            Valid("warm"),
            async () => seen.AddRange(await Take(ctx, queue.Url)),
            () => seen.Contains("warm"),
            () => $"the warm-up entry never arrived in 120 s; saw {Repr(seen)}",
            warm => $"the warm-up entry failed: {EventsFidelity.EntriesRepr(warm)}");

        PutEventsRequestEntry[] bare =
        [
            new() { EventBusName = busArn },
            new() { EventBusName = busArn, Resources = ["resource-a"] },
            new() { EventBusName = busArn, Time = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc) },
        ];
        var whole = await Put(ctx, bare);
        Ensure(whole.HttpStatusCode == HttpStatusCode.OK, $"a batch of bare entries answered HTTP {(int)whole.HttpStatusCode}");
        Ensure(whole.FailedEntryCount == bare.Length, $"FailedEntryCount was {Repr(whole.FailedEntryCount)} for {bare.Length} bare entries");
        Ensure(
            Results(whole).SequenceEqual(Enumerable.Repeat(SourceMissing, bare.Length)),
            $"bare entries returned {EventsFidelity.EntriesRepr(whole)}");

        var mixed = await Put(ctx, new PutEventsRequestEntry { EventBusName = busArn }, Valid("sibling"), new PutEventsRequestEntry { EventBusName = busArn });
        Ensure(mixed.FailedEntryCount == 2, $"FailedEntryCount was {Repr(mixed.FailedEntryCount)} for two bare entries and one valid");
        Ensure(
            Results(mixed).SequenceEqual([SourceMissing, (null, null, true), SourceMissing]),
            $"the mixed batch returned {EventsFidelity.EntriesRepr(mixed)}");

        var arrived = new List<string>();
        var waited = FidelityTime.StartNew();
        while (!arrived.Contains("sibling"))
        {
            Ensure(waited.Elapsed.TotalSeconds < 120, $"the valid sibling never arrived; saw {Repr(arrived)}");
            arrived.AddRange(await Take(ctx, queue.Url));
        }

        var window = FidelityTime.StartNew();
        while (window.Elapsed.TotalSeconds < Math.Max(10.0, 3 * latency))
        {
            arrived.AddRange(await Take(ctx, queue.Url));
        }

        // A late copy of the warm-up is a legal redelivery; anything else came from a failed entry.
        Ensure(arrived.All(m => m is "sibling" or "warm"), $"the queue received {Repr(arrived)}");
    }

    private static IEnumerable<(string? Code, string? Message, bool HasId)> Results(PutEventsResponse response) =>
        (response.Entries ?? []).Select(e => (e.ErrorCode, e.ErrorMessage, e.EventId is not null))!;

    /// <summary>Receive, delete and return the <c>mark</c> of each event in one short poll of the queue.</summary>
    private static async Task<IEnumerable<string>> Take(FidelityContext ctx, string url) =>
        (await Pull(ctx, url, 1)).Select(e => EventsFidelity.DetailString(e, "mark") ?? "<unmarked>");
}
