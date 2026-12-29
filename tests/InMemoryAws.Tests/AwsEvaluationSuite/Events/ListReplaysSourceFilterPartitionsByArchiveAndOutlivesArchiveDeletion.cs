// Translated from behavioral/events/check_list_replays_source_filter_partitions_by_archive_and_outlives_archive_deletion.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.RegularExpressions;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsReplayListing;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.list-replays-source-filter-partitions-by-archive-and-outlives-archive-deletion</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListReplaysSourceFilterPartitionsByArchiveAndOutlivesArchiveDeletion
{
    private const string Check = "list-replays-source-filter-partitions-by-archive-and-outlives-archive-deletion";

    /// <summary>
    /// ListReplays filtered by EventSourceArn lists only the replays started from that archive,
    /// and a replay stays listed under its archive's ARN after the archive itself is deleted.
    /// </summary>
    [Test]
    [DisplayName("events.list-replays-source-filter-partitions-by-archive-and-outlives-archive-deletion")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var bus = FidelityContext.UniqueName("sim2real-lrsrc-bus-");
        var busArn = (await events.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = EventsFidelity.Tags(Check) })).EventBusArn;
        ctx.OnCleanup(() => DeleteBus(ctx, bus));
        var prefix = $"arn:[^:]+:events:{Regex.Escape(ctx.Region)}:{Regex.Escape(ctx.Account)}:";
        Ensure(Regex.IsMatch(busArn, $@"\A{prefix}event-bus/{Regex.Escape(bus)}\z"), $"event bus ARN has an unexpected form: {Repr(busArn)}");

        var first = FidelityContext.UniqueName("sim2real-lrsrc-one-");
        var firstArn = (await events.CreateArchiveAsync(new CreateArchiveRequest { ArchiveName = first, EventSourceArn = busArn })).ArchiveArn;
        ctx.OnCleanup(DropArchive(ctx, first));
        var second = FidelityContext.UniqueName("sim2real-lrsrc-two-");
        var secondArn = (await events.CreateArchiveAsync(new CreateArchiveRequest { ArchiveName = second, EventSourceArn = busArn })).ArchiveArn;
        ctx.OnCleanup(DropArchive(ctx, second));
        foreach (var (name, arn) in new[] { (first, firstArn), (second, secondArn) })
        {
            Ensure(Regex.IsMatch(arn, $@"\A{prefix}archive/{Regex.Escape(name)}\z"), $"archive ARN has an unexpected form: {Repr(arn)}");
        }

        Ensure(firstArn != secondArn, $"two archives must have distinct ARNs, both are {Repr(firstArn)}");
        foreach (var name in new[] { first, second })
        {
            var state = await Settled(ctx, name, $"archive {name} to settle");
            Ensure(state == "ENABLED", $"archive {name} settled {Repr(state)}, expected ENABLED");
        }

        var now = FidelityTime.UtcNow.UtcDateTime;
        async Task<string> StartReplay(string namePrefix, string archiveArn)
        {
            var name = FidelityContext.UniqueName(namePrefix);
            await events.StartReplayAsync(new StartReplayRequest
            {
                ReplayName = name,
                EventSourceArn = archiveArn,
                Destination = new ReplayDestination { Arn = busArn },
                EventStartTime = now.AddMinutes(-40),
                EventEndTime = now.AddMinutes(-30),
            });
            ctx.OnCleanup(() => EndReplay(ctx, name));
            return name;
        }

        var fromFirst = await StartReplay("sim2real-lrsrc-rp1-", firstArn);
        var fromSecond = await StartReplay("sim2real-lrsrc-rp2-", secondArn);
        List<string> Ours(Dictionary<string, string?> listed) => Sorted(listed.Keys.Where(n => n == fromFirst || n == fromSecond));

        var listedFirst = await Until(ctx, () => ReplaysOf(ctx, firstArn), m => m.ContainsKey(fromFirst), "the first archive's replay to list");
        Ensure(
            Ours(listedFirst).SequenceEqual([fromFirst]),
            $"filtering on the first archive must list only its own replay of ours, got {Repr(Ours(listedFirst))}");
        var stray = listedFirst.Where(kv => kv.Value != firstArn).ToDictionary(kv => kv.Key, kv => kv.Value);
        Ensure(stray.Count == 0, $"entries listed under the first archive carry another EventSourceArn: {Repr(stray)}");

        var listedSecond = await Until(ctx, () => ReplaysOf(ctx, secondArn), m => m.ContainsKey(fromSecond), "the second archive's replay to list");
        Ensure(
            Ours(listedSecond).SequenceEqual([fromSecond]),
            $"filtering on the second archive must list only its own replay of ours, got {Repr(Ours(listedSecond))}");

        await EndReplay(ctx, fromSecond);
        await events.DeleteArchiveAsync(new DeleteArchiveRequest { ArchiveName = second });
        await Until(ctx, () => ArchiveAbsent(ctx, second), absent => absent, "the deleted archive to read absent");

        var after = await Until(ctx, () => ReplaysOf(ctx, secondArn), m => m.ContainsKey(fromSecond), "the deleted archive's replay to stay listed");
        Ensure(after[fromSecond] == secondArn, $"the replay must keep its archive's ARN as EventSourceArn, got {Repr(after[fromSecond])}");
        var described = await events.DescribeReplayAsync(new DescribeReplayRequest { ReplayName = fromSecond });
        Ensure(described.EventSourceArn == secondArn, $"DescribeReplay must still name the deleted archive, got {Repr(described.EventSourceArn)}");
        var remaining = await ReplaysOf(ctx, firstArn);
        Ensure(
            Ours(remaining).SequenceEqual([fromFirst]),
            $"deleting the second archive must not move replays under the first, got {Repr(Ours(remaining))}");
    }

    private static async Task<bool> ArchiveAbsent(FidelityContext ctx, string name)
    {
        var error = await FidelityContext.CaptureError(() => ctx.Events.DescribeArchiveAsync(new DescribeArchiveRequest { ArchiveName = name }));
        return error switch
        {
            null => false,
            { Code: EventsFidelity.NotFound } => true,
            _ => throw error.Exception,
        };
    }
}
