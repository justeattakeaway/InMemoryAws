using Amazon.EventBridge;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// What v1.0.5's <c>list-replays-source-filter-*</c> checks each define for themselves, once: the
/// polled read, ListReplays filtered by an archive's ARN, and the cleanups that end a replay in flight
/// and delete a bus once its archives' managed rules are gone.
/// </summary>
public static class EventsReplayListing
{
    /// <summary>How long an archive or a listing may take to settle.</summary>
    public const double SettleS = 90.0;

    /// <summary>Poll <paramref name="read"/> until <paramref name="done"/> holds; raise naming the last value on timeout.</summary>
    public static async Task<T> Until<T>(FidelityContext ctx, Func<Task<T>> read, Func<T, bool> done, string what)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(done);
        var capS = Math.Max(5.0, Math.Min(SettleS, ctx.TimeLeftSeconds - 10.0));
        var started = FidelityTime.StartNew();
        while (true)
        {
            var last = await read();
            if (done(last))
            {
                return last;
            }

            if (started.Elapsed.TotalSeconds > capS)
            {
                throw Fail($"gave up after {EventsEveryEventControl.Whole(capS)}s waiting for {what}; last read {Repr(last)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>The archive's state once it is <c>ENABLED</c> or <c>CREATE_FAILED</c>.</summary>
    public static Task<string?> Settled(FidelityContext ctx, string archive, string what)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var events = ctx.Events;
        return Until(
            ctx,
            async () => (await events.DescribeArchiveAsync(new DescribeArchiveRequest { ArchiveName = archive })).State?.Value,
            s => s is "ENABLED" or "CREATE_FAILED",
            what);
    }

    /// <summary>Every replay ListReplays reports for one archive, as name to EventSourceArn, following <c>NextToken</c>.</summary>
    public static async Task<Dictionary<string, string?>> ReplaysOf(FidelityContext ctx, string archiveArn)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var found = new Dictionary<string, string?>();
        string? token = null;
        do
        {
            var page = await ctx.Events.ListReplaysAsync(new ListReplaysRequest { EventSourceArn = archiveArn, NextToken = token });
            foreach (var r in page.Replays ?? [])
            {
                found[r.ReplayName] = r.EventSourceArn;
            }

            token = page.NextToken;
        }
        while (!string.IsNullOrEmpty(token));

        return found;
    }

    /// <summary>A replay still in flight is cancelled, so it ends with the check.</summary>
    public static async Task EndReplay(FidelityContext ctx, string name)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var events = ctx.Events;
        if (!await Live(events, name))
        {
            return;
        }

        var error = await FidelityContext.CaptureError(() => events.CancelReplayAsync(new CancelReplayRequest { ReplayName = name }));

        // It may have finished since the read; only a read showing it ended accepts that.
        if (error is not null && (error.Code != "IllegalStatusException" || await Live(events, name)))
        {
            throw error.Exception;
        }
    }

    /// <summary>Delete the bus once its archives' managed rules are gone; any other refusal raises.</summary>
    public static async Task DeleteBus(FidelityContext ctx, string name)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var events = ctx.Events;
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var error = await FidelityContext.CaptureError(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = name }));
            if (error is null)
            {
                return;
            }

            // An archive's managed rule leaves the bus shortly after DeleteArchive returns.
            var held = error.Code == "ValidationException" && error.Message == "EventBus can't be deleted since it has rules.";
            if (!held || attempt == 7)
            {
                throw error.Exception;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(Math.Pow(2, attempt), 16)));
        }
    }

    /// <summary>Delete the archive, tolerating only that it is already gone.</summary>
    public static Func<Task> DropArchive(FidelityContext ctx, string name)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var events = ctx.Events;
        return Teardown(() => events.DeleteArchiveAsync(new DeleteArchiveRequest { ArchiveName = name }), NotFound);
    }

    private static async Task<bool> Live(AmazonEventBridgeClient events, string name) =>
        (await events.DescribeReplayAsync(new DescribeReplayRequest { ReplayName = name })).State?.Value is "STARTING" or "RUNNING";
}
