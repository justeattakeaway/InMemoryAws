// Translated from behavioral/events/check_list_replays_source_filter_naming_an_event_bus_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.RegularExpressions;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsReplayListing;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.list-replays-source-filter-naming-an-event-bus-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListReplaysSourceFilterNamingAnEventBusRejected
{
    private const string Check = "list-replays-source-filter-naming-an-event-bus-rejected";
    private const string NotAnArchive = "Parameter EventSourceArn is not valid. Reason: Must contain an archive ARN.";

    /// <summary>
    /// ListReplays refuses an event bus ARN as its EventSourceArn filter, though the bus has a
    /// replayed archive; that archive's ARN lists the replay and an unknown archive's ARN lists none.
    /// </summary>
    [Test]
    [DisplayName("events.list-replays-source-filter-naming-an-event-bus-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var bus = FidelityContext.UniqueName("sim2real-lrbus-bus-");
        var busArn = (await events.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = EventsFidelity.Tags(Check) })).EventBusArn;
        ctx.OnCleanup(() => DeleteBus(ctx, bus));
        var prefix = $"arn:[^:]+:events:{Regex.Escape(ctx.Region)}:{Regex.Escape(ctx.Account)}:";
        Ensure(Regex.IsMatch(busArn, $@"\A{prefix}event-bus/{Regex.Escape(bus)}\z"), $"event bus ARN has an unexpected form: {Repr(busArn)}");
        var archive = FidelityContext.UniqueName("sim2real-lrbus-arc-");
        var archiveArn = (await events.CreateArchiveAsync(new CreateArchiveRequest { ArchiveName = archive, EventSourceArn = busArn })).ArchiveArn;
        ctx.OnCleanup(() => events.DeleteArchiveAsync(new DeleteArchiveRequest { ArchiveName = archive }));
        Ensure(Regex.IsMatch(archiveArn, $@"\A{prefix}archive/{Regex.Escape(archive)}\z"), $"archive ARN has an unexpected form: {Repr(archiveArn)}");
        var state = await Settled(ctx, archive, "the archive to settle");
        Ensure(state == "ENABLED", $"the archive settled {Repr(state)}, expected ENABLED");

        var now = FidelityTime.UtcNow.UtcDateTime;
        var replay = FidelityContext.UniqueName("sim2real-lrbus-rp-");
        await events.StartReplayAsync(new StartReplayRequest
        {
            ReplayName = replay,
            EventSourceArn = archiveArn,
            Destination = new ReplayDestination { Arn = busArn },
            EventStartTime = now.AddMinutes(-50),
            EventEndTime = now.AddMinutes(-45),
        });
        ctx.OnCleanup(() => EndReplay(ctx, replay));

        var listed = await Until(ctx, () => NamesUnder(ctx, archiveArn), n => n.Contains(replay), "the replay to list under its archive");
        Ensure(listed.Contains(replay), $"the archive's own ARN must list its replay, got {Repr(Sorted(listed))}");

        var got = await EventsFidelity.Refusal(
            () => events.ListReplaysAsync(new ListReplaysRequest { EventSourceArn = busArn }),
            answer => $"the call was expected to be refused but answered {Repr((answer.Replays ?? []).Select(r => r.ReplayName).ToList())}");
        Ensure(
            got == ("ValidationException", NotAnArchive),
            $"an event bus ARN as the EventSourceArn filter must be refused as not an archive, got {Repr(got)}");

        var unknownArn = archiveArn[..^archive.Length] + FidelityContext.UniqueName("sim2real-lrbus-none-");
        var unknown = await NamesUnder(ctx, unknownArn);
        Ensure(unknown.Count == 0, $"an archive ARN nothing was created under must list no replays, got {Repr(Sorted(unknown))}");

        var again = await NamesUnder(ctx, archiveArn);
        Ensure(again.Contains(replay), $"the refused filter must leave the archive's listing intact, got {Repr(Sorted(again))}");
    }

    private static async Task<HashSet<string>> NamesUnder(FidelityContext ctx, string sourceArn) => [.. (await ReplaysOf(ctx, sourceArn)).Keys];
}
