// Translated from behavioral/events/check_put_events_time_member_counts_fourteen_bytes_toward_the_size_limit_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.put-events-time-member-counts-fourteen-bytes-toward-the-size-limit-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutEventsTimeMemberCountsFourteenBytesTowardTheSizeLimitRejected
{
    private const string Check = "put-events-time-member-counts-fourteen-bytes-toward-the-size-limit-rejected";
    private const int Limit = 1_048_576;
    private const int TimeBytes = 14;
    private const string Source = "sim2real.clock";
    private const string DetailType = "TimedEntry";
    private const string OverLimit = "Total size of the entries in the request is over the limit.";
    private static readonly DateTime Stamp = new(2026, 3, 1, 12, 0, 0, DateTimeKind.Utc);

    /// <summary>An entry whose Source, DetailType and Detail total <paramref name="size"/> bytes, with or without Time.</summary>
    private static PutEventsRequestEntry Entry(string bus, int size, bool timed)
    {
        const string shell = "{\"body\":\"\"}";
        var body = new string('t', size - Source.Length - DetailType.Length - shell.Length);
        var entry = new PutEventsRequestEntry { EventBusName = bus, Source = Source, DetailType = DetailType, Detail = "{\"body\":\"" + body + "\"}" };
        if (timed)
        {
            entry.Time = Stamp;
        }

        return entry;
    }

    private static string OneId(PutEventsResponse response, string label)
    {
        Ensure(response.FailedEntryCount == 0, $"{label}: entry failed: {EntriesRepr(response)}");
        var entries = response.Entries ?? [];
        Ensure(entries.Count == 1 && !string.IsNullOrEmpty(entries[0].EventId), $"{label}: got {EntriesRepr(response)}");
        return entries[0].EventId;
    }

    /// <summary>
    /// A Time member adds 14 bytes to an entry's size: 14 bytes under 1 MiB with Time is accepted,
    /// 13 bytes under with Time is refused whole with ValidationException, and the same entry
    /// without Time is accepted.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-putevents.html
    /// </summary>
    [Test]
    [DisplayName("events.put-events-time-member-counts-fourteen-bytes-toward-the-size-limit-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ev = ctx.Events;
        var bus = FidelityContext.UniqueName("sim2real-clock-bus-");
        await ev.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(Check) });
        ctx.OnCleanup(() => ev.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }));

        var fits = await ev.PutEventsAsync(new PutEventsRequest { Entries = [Entry(bus, Limit - TimeBytes, timed: true)] });
        OneId(fits, "an entry 14 bytes under 1 MiB carrying Time");

        var (code, message) = await Refusal(
            () => ev.PutEventsAsync(new PutEventsRequest { Entries = [Entry(bus, Limit - TimeBytes + 1, timed: true)] }),
            result => $"expected PutEvents to be refused, but it answered {EntriesRepr(result)}");
        Ensure(code == "ValidationException", $"an entry 13 bytes under 1 MiB with Time gave {Repr(code)}");
        Ensure(message == OverLimit, $"an entry 13 bytes under 1 MiB with Time gave {Repr(message)}");

        var untimed = await ev.PutEventsAsync(new PutEventsRequest { Entries = [Entry(bus, Limit - TimeBytes + 1, timed: false)] });
        OneId(untimed, "the same entry 13 bytes under 1 MiB without Time");
    }
}
