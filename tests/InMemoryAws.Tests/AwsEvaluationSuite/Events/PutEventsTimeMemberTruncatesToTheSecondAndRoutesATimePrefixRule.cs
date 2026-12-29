// Translated from behavioral/events/check_put_events_time_member_truncates_to_the_second_and_routes_a_time_prefix_rule.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Globalization;
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsRoutedQueues;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.put-events-time-member-truncates-to-the-second-and-routes-a-time-prefix-rule</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutEventsTimeMemberTruncatesToTheSecondAndRoutesATimePrefixRule
{
    private const string TagValue = "put-events-time-member";

    // The undated entry's envelope time lies between the call's start and end; this margin absorbs
    // the whole-second truncation and the client's clock offset.
    private static readonly TimeSpan Margin = TimeSpan.FromSeconds(5);

    /// <summary>
    /// An entry's Time becomes the envelope time truncated to the whole second, a time-prefix rule
    /// routes on that value (23:59:59.999 stays on its day), and an entry without Time carries the
    /// time of the call.
    /// </summary>
    [Test]
    [DisplayName("events.put-events-time-member-truncates-to-the-second-and-routes-a-time-prefix-rule")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var source = FidelityContext.UniqueName("sim2real.evtime.");

        var day = FidelityTime.UtcNow.UtcDateTime.Date.AddDays(-1);
        var dayText = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var earlierDay = day.AddDays(-1);

        var (bus, _) = await NewBus(ctx, "sim2real-evtime-", TagValue);
        var datedUrl = await WireRule(ctx, bus, new JsonObject
        {
            ["source"] = new JsonArray(source),
            ["time"] = new JsonArray(new JsonObject { ["prefix"] = dayText }),
        });
        var undatedUrl = await WireRule(ctx, bus, new JsonObject
        {
            ["source"] = new JsonArray(source),
            ["detail"] = new JsonObject { ["tag"] = new JsonArray("undated", "ready") },
        });

        PutEventsRequestEntry Entry(string detailType, string tag, DateTime? time) => new()
        {
            EventBusName = bus, Source = source, DetailType = detailType, Detail = Dumps(new JsonObject { ["tag"] = tag }), Time = time,
        };

        // New rules may not route at once: resend one entry per rule until both have arrived.
        var latency = 0.0;
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var sentAt = FidelityTime.StartNew();
            var ready = await Put(ctx, Entry("readiness", "ready-dated", At(day, 0, 0, 1, 0)), Entry("readiness", "ready", null));
            Ensure(ready.FailedEntryCount == 0, $"a readiness entry failed: {EventsFidelity.EntriesRepr(ready)}");
            var (seenDated, seenUndated) = (false, false);
            while (sentAt.Elapsed.TotalSeconds < 15 && !(seenDated && seenUndated))
            {
                seenDated |= (await Pull(ctx, datedUrl, 1)).Any(e => (string?)e["detail"]!["tag"] == "ready-dated");
                seenUndated |= (await Pull(ctx, undatedUrl, 1)).Any(e => (string?)e["detail"]!["tag"] == "ready");
            }

            if (seenDated && seenUndated)
            {
                latency = sentAt.Elapsed.TotalSeconds;
                break;
            }

            Ensure(
                attempt < 7,
                $"readiness not delivered in 8 attempts: dated rule {Repr(seenDated)}, undated rule {Repr(seenUndated)}");
        }

        (string Tag, DateTime? When)[] plan =
        [
            ("midday", At(day, 12, 34, 56, 789)),
            ("last-instant", At(day, 23, 59, 59, 999)),
            ("day-before", At(earlierDay, 12, 34, 56, 0)),
            ("undated", null),
        ];
        var started = FidelityTime.StartNew();
        var calledAt = FidelityTime.UtcNow;
        var resp = await Put(ctx, [.. plan.Select(p => Entry("graded", p.Tag, p.When))]);
        var returnedAt = FidelityTime.UtcNow;
        Ensure(resp.FailedEntryCount == 0, $"an entry failed: {EventsFidelity.EntriesRepr(resp)}");
        var ids = new Dictionary<string, string>();
        foreach (var ((tag, _), result) in plan.Zip(resp.Entries))
        {
            ids[result.EventId] = tag;
        }

        Ensure(ids.Count == plan.Length, $"EventIds are not distinct: {EventsFidelity.EntriesRepr(resp)}");

        var dated = new Dictionary<string, JsonObject>();
        var undated = new Dictionary<string, JsonObject>();
        var stray = new List<(string, string)>();

        async Task Collect()
        {
            foreach (var (name, url, store) in new[] { ("dated", datedUrl, dated), ("undated", undatedUrl, undated) })
            {
                foreach (var env in await Pull(ctx, url, 1))
                {
                    var id = env["id"]!.GetValue<string>();
                    if (ids.TryGetValue(id, out var tag))
                    {
                        store[tag] = env;
                    }
                    else if ((string?)env["detail-type"] != "readiness")
                    {
                        stray.Add((name, id));
                    }
                }
            }
        }

        while (!(dated.ContainsKey("midday") && dated.ContainsKey("last-instant") && undated.ContainsKey("undated")))
        {
            Ensure(
                started.Elapsed.TotalSeconds < 120,
                $"within 120 s the dated rule got {Repr(Sorted(dated.Keys))} and the undated rule {Repr(Sorted(undated.Keys))}");
            await Collect();
        }

        var gradedLatency = started.Elapsed.TotalSeconds;

        Ensure(
            (string?)dated["midday"]["time"] == $"{dayText}T12:34:56Z",
            $"Time {dayText} 12:34:56.789 was delivered as {Repr(dated["midday"]["time"])}");
        Ensure(
            (string?)dated["last-instant"]["time"] == $"{dayText}T23:59:59Z",
            $"Time {dayText} 23:59:59.999 was delivered as {Repr(dated["last-instant"]["time"])}");
        var undatedTime = DateTimeOffset.ParseExact(
            undated["undated"]["time"]!.GetValue<string>(), "yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);
        Ensure(
            calledAt - Margin <= undatedTime && undatedTime <= returnedAt + Margin,
            $"the entry without Time was stamped {Repr(undated["undated"]["time"])}; the call ran from " +
            $"{Repr(calledAt.ToString("O", CultureInfo.InvariantCulture))} to {Repr(returnedAt.ToString("O", CultureInfo.InvariantCulture))}");

        // The day-before entry matches neither rule, and the undated one is not on the rule's day.
        var windowLength = Math.Max(10.0, Math.Max(3 * latency, 3 * gradedLatency));
        var window = FidelityTime.StartNew();
        while (window.Elapsed.TotalSeconds < windowLength)
        {
            await Collect();
        }

        var wrong = Sorted(dated.Keys.Where(t => t is not ("midday" or "last-instant")));
        wrong.AddRange(Sorted(undated.Keys.Where(t => t != "undated").Select(t => $"undated-rule:{t}")));
        Ensure(
            wrong.Count == 0 && stray.Count == 0,
            $"entries reached a rule their time or detail does not match: {Repr(wrong)}, unknown events: {Repr(stray)}");
    }

    private static DateTime At(DateTime day, int hour, int minute, int second, int millisecond) =>
        new(day.Year, day.Month, day.Day, hour, minute, second, millisecond, DateTimeKind.Utc);

    /// <summary>A rule on <paramref name="bus"/> delivering to a queue of its own; returns the queue URL.</summary>
    private static async Task<string> WireRule(FidelityContext ctx, string bus, JsonObject pattern)
    {
        var queue = await NewQueue(ctx, "sim2real-evtime-", TagValue);
        var (rule, ruleArn) = await NewRule(ctx, bus, "sim2real-evtime-", Dumps(pattern), TagValue);
        await Point(ctx, bus, rule, ruleArn, queue, "inbox", "PutTargets failed");
        return queue.Url;
    }
}
