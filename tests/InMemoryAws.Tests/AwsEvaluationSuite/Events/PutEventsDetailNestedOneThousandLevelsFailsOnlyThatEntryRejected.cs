// Translated from behavioral/events/check_put_events_detail_nested_one_thousand_levels_fails_only_that_entry_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.put-events-detail-nested-one-thousand-levels-fails-only-that-entry-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutEventsDetailNestedOneThousandLevelsFailsOnlyThatEntryRejected
{
    private const string Check = "put-events-detail-nested-one-thousand-levels-fails-only-that-entry-rejected";
    private const string Source = "sim2real.depth";
    private const string DetailType = "NestedEntry";

    /// <summary>A JSON document of <paramref name="objects"/> nested objects around a scalar leaf.</summary>
    private static string Nested(int objects) =>
        string.Concat(Enumerable.Repeat("{\"n\":", objects)) + "\"leaf\"" + new string('}', objects);

    /// <summary>
    /// PutEvents processes Detail nested up to 1000 levels: in one batch, 999 nested objects
    /// around a leaf are accepted and 1000 fail only that entry with MalformedDetail,
    /// the results keeping request order.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/APIReference/API_PutEvents.html
    /// </summary>
    [Test]
    [DisplayName("events.put-events-detail-nested-one-thousand-levels-fails-only-that-entry-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ev = ctx.Events;
        var bus = FidelityContext.UniqueName("sim2real-depth-bus-");
        await ev.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(Check) });
        ctx.OnCleanup(() => ev.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }));

        PutEventsRequestEntry Entry(int objects) => new() { EventBusName = bus, Source = Source, DetailType = DetailType, Detail = Nested(objects) };

        var batch = await ev.PutEventsAsync(new PutEventsRequest { Entries = [Entry(999), Entry(1000), Entry(998)] });
        var results = batch.Entries ?? [];
        Ensure(batch.FailedEntryCount == 1, $"expected exactly one failed entry, got {Repr(batch.FailedEntryCount)}: {EntriesRepr(batch)}");
        Ensure(results.Count == 3, $"expected one result per entry, got {EntriesRepr(batch)}");

        var deep = results[1];
        Ensure(deep.EventId is null, $"the 1000-level entry was given an event id: {Repr(EntryRepr(deep))}");
        Ensure(deep.ErrorCode == "MalformedDetail", $"the 1000-level entry gave {Repr(EntryRepr(deep))}");
        Ensure(deep.ErrorMessage == "Detail is malformed.", $"the 1000-level entry gave {Repr(EntryRepr(deep))}");

        foreach (var position in new[] { 0, 2 })
        {
            var ok = results[position];
            Ensure(
                !string.IsNullOrEmpty(ok.EventId) && ok.ErrorCode is null,
                $"the entry at position {position}, under the depth limit, was not accepted: {Repr(EntryRepr(ok))}");
        }

        Ensure(results[0].EventId != results[2].EventId, $"accepted entries share an id: {EntriesRepr(batch)}");

        var alone = await ev.PutEventsAsync(new PutEventsRequest { Entries = [Entry(999)] });
        Ensure(
            alone.FailedEntryCount == 0 && !string.IsNullOrEmpty(alone.Entries[0].EventId),
            $"999 nested objects sent alone were not accepted: {EntriesRepr(alone)}");
    }
}
