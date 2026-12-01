// Translated from behavioral/events/check_put_events_request_one_byte_over_one_mib_rejected_and_at_one_mib_accepted.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.put-events-request-one-byte-over-one-mib-rejected-and-at-one-mib-accepted</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutEventsRequestOneByteOverOneMibRejectedAndAtOneMibAccepted
{
    private const string Check = "put-events-request-one-byte-over-one-mib-rejected-and-at-one-mib-accepted";
    private const int Limit = 1_048_576;
    private const string Source = "sim2real.sizing";
    private const string DetailType = "SizeBoundary";
    private const string OverLimit = "Total size of the entries in the request is over the limit.";

    /// <summary>An entry whose Source + DetailType + Detail come to exactly <paramref name="size"/> UTF-8 bytes.</summary>
    private static PutEventsRequestEntry Sized(string bus, int size)
    {
        const string shell = "{\"fill\":\"\"}";
        var fill = size - Source.Length - DetailType.Length - shell.Length;
        var detail = "{\"fill\":\"" + new string('a', fill) + "\"}";
        return new PutEventsRequestEntry { EventBusName = bus, Source = Source, DetailType = DetailType, Detail = detail };
    }

    /// <summary>
    /// Two entries summing to exactly 1 MiB are both accepted; one byte more is refused with
    /// ValidationException and its over-the-limit message; the original pair is accepted again.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-putevents.html
    /// </summary>
    [Test]
    [DisplayName("events.put-events-request-one-byte-over-one-mib-rejected-and-at-one-mib-accepted")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ev = ctx.Events;
        var bus = FidelityContext.UniqueName("sim2real-sizing-bus-");
        await ev.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(Check) });
        ctx.OnCleanup(() => ev.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }));

        const int half = Limit / 2;
        List<PutEventsRequestEntry> AtLimit() => [Sized(bus, half), Sized(bus, half)];
        var accepted = await ev.PutEventsAsync(new PutEventsRequest { Entries = AtLimit() });
        Ensure(accepted.FailedEntryCount == 0, $"a request at 1 MiB had failures: {EntriesRepr(accepted)}");
        var ids = (accepted.Entries ?? []).Select(e => e.EventId).ToList();
        Ensure(
            ids.Count == 2 && ids.All(id => !string.IsNullOrEmpty(id)) && ids[0] != ids[1],
            $"expected two distinct event ids for the two entries at 1 MiB, got {EntriesRepr(accepted)}");

        var (code, message) = await Refusal(
            () => ev.PutEventsAsync(new PutEventsRequest { Entries = [Sized(bus, half), Sized(bus, half + 1)] }),
            result => $"expected PutEvents to be refused, but it answered {EntriesRepr(result)}");
        Ensure(code == "ValidationException", $"a request one byte over 1 MiB gave code {Repr(code)}");
        Ensure(message == OverLimit, $"a request one byte over 1 MiB gave message {Repr(message)}");

        var again = await ev.PutEventsAsync(new PutEventsRequest { Entries = AtLimit() });
        Ensure(
            again.FailedEntryCount == 0 && again.Entries.Count == 2,
            $"the 1 MiB request was not accepted again after the refusal: {EntriesRepr(again)}");
        Ensure(
            again.Entries.All(e => !string.IsNullOrEmpty(e.EventId)),
            $"the repeated 1 MiB request returned an entry without an event id: {EntriesRepr(again)}");
    }
}
