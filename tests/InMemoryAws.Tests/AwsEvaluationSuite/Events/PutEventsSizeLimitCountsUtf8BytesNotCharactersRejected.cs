// Translated from behavioral/events/check_put_events_size_limit_counts_utf8_bytes_not_characters_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.put-events-size-limit-counts-utf8-bytes-not-characters-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutEventsSizeLimitCountsUtf8BytesNotCharactersRejected
{
    private const string Check = "put-events-size-limit-counts-utf8-bytes-not-characters-rejected";
    private const int Limit = 1_048_576;
    private const string Source = "sim2real.encoding";
    private const string DetailType = "Utf8Entry";
    private const string TwoByte = "é"; // one character, two bytes in UTF-8
    private const string OverLimit = "Total size of the entries in the request is over the limit.";

    /// <summary>An entry whose Detail text is <paramref name="accented"/> two-byte characters then <paramref name="plain"/> ASCII.</summary>
    private static PutEventsRequestEntry Entry(string bus, int accented, int plain)
    {
        var detail = "{\"text\":\"" + string.Concat(Enumerable.Repeat(TwoByte, accented)) + new string('e', plain) + "\"}";
        return new PutEventsRequestEntry { EventBusName = bus, Source = Source, DetailType = DetailType, Detail = detail };
    }

    /// <summary>(characters, UTF-8 bytes) over Source, DetailType and Detail.</summary>
    private static (int, int) Size(PutEventsRequestEntry entry)
    {
        var text = entry.Source + entry.DetailType + entry.Detail;
        return (text.Length, Encoding.UTF8.GetByteCount(text));
    }

    private static void Accepted(PutEventsResponse response, string label)
    {
        var entries = response.Entries ?? [];
        Ensure(
            response.FailedEntryCount == 0 && entries.Count == 1 && !string.IsNullOrEmpty(entries[0].EventId),
            $"{label} was not accepted: {EntriesRepr(response)}");
    }

    /// <summary>
    /// The 1 MiB PutEvents limit counts UTF-8 bytes: an entry of 1 MiB characters with one
    /// two-byte character is refused, while the all-ASCII form and the form one character
    /// shorter are accepted.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-putevents.html
    /// </summary>
    [Test]
    [DisplayName("events.put-events-size-limit-counts-utf8-bytes-not-characters-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ev = ctx.Events;
        var bus = FidelityContext.UniqueName("sim2real-encoding-bus-");
        await ev.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(Check) });
        ctx.OnCleanup(() => ev.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }));

        var frame = Source.Length + DetailType.Length + "{\"text\":\"\"}".Length;
        var room = Limit - frame;

        var asciiEntry = Entry(bus, 0, room);
        Ensure(Size(asciiEntry) == (Limit, Limit), $"ASCII entry sized {Repr(Size(asciiEntry))}");
        Accepted(await ev.PutEventsAsync(new PutEventsRequest { Entries = [asciiEntry] }), "an all-ASCII entry of exactly 1 MiB");

        var accentedEntry = Entry(bus, 1, room - 1);
        Ensure(Size(accentedEntry) == (Limit, Limit + 1), $"accented entry sized {Repr(Size(accentedEntry))}");
        var (code, message) = await Refusal(
            () => ev.PutEventsAsync(new PutEventsRequest { Entries = [accentedEntry] }),
            result => $"expected PutEvents to be refused, but it answered {EntriesRepr(result)}");
        Ensure(code == "ValidationException", $"1 MiB characters but 1 MiB + 1 bytes gave {Repr(code)}");
        Ensure(message == OverLimit, $"1 MiB characters but 1 MiB + 1 bytes gave {Repr(message)}");

        var trimmedEntry = Entry(bus, 1, room - 2);
        Ensure(Size(trimmedEntry) == (Limit - 1, Limit), $"trimmed entry sized {Repr(Size(trimmedEntry))}");
        var trimmed = await ev.PutEventsAsync(new PutEventsRequest { Entries = [trimmedEntry] });
        Accepted(trimmed, "the accented entry trimmed to 1 MiB of bytes");
    }
}
