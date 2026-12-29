using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsRoutedQueues;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// The warm-ups v1.0.5's PutEvents checks share: <c>_wait_until_routed</c>, and the resend loop that
/// measures how long a new rule's first delivery takes.
/// </summary>
public static class EventsWarmUp
{
    /// <summary>The detail-type of <see cref="UntilRouted"/>'s entries, which a check leaves out of what it grades.</summary>
    public const string DetailType = "warm-up";

    /// <summary>Send one warm-up entry at a time until one reaches the queue, so its policy is in effect.</summary>
    public static async Task UntilRouted(FidelityContext ctx, string bus, string source, string url)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var budget = Math.Max(20.0, Math.Min(120.0, ctx.TimeLeftSeconds - 120.0));
        var started = FidelityTime.StartNew();
        for (var i = 0; i < 10; i++)
        {
            await Put(ctx, new PutEventsRequestEntry { EventBusName = bus, Source = source, DetailType = DetailType, Detail = "{}" });
            var sent = FidelityTime.StartNew();
            while (sent.Elapsed.TotalSeconds < 12.0)
            {
                if ((await Pull(ctx, url, 2)).Any(e => (string?)e["detail-type"] == DetailType))
                {
                    return;
                }

                if (started.Elapsed.TotalSeconds > budget)
                {
                    throw Fail($"no warm-up entry reached the queue on {Repr(bus)} in {EventsEveryEventControl.Whole(budget)}s");
                }
            }
        }

        throw Fail($"no warm-up entry reached the queue on {Repr(bus)} after 10 sends");
    }

    /// <summary>
    /// Resends <paramref name="entry"/> every 15 seconds, for up to 120, until <paramref name="arrived"/>
    /// holds after a <paramref name="receive"/>; returns the seconds from the last send to its arrival.
    /// <paramref name="never"/> and <paramref name="failed"/> (given the response) word the two failures.
    /// </summary>
    public static async Task<double> Resend(
        FidelityContext ctx, PutEventsRequestEntry entry, Func<Task> receive, Func<bool> arrived, Func<string> never, Func<PutEventsResponse, string> failed)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(receive);
        ArgumentNullException.ThrowIfNull(arrived);
        ArgumentNullException.ThrowIfNull(never);
        ArgumentNullException.ThrowIfNull(failed);
        var warm = FidelityTime.StartNew();
        while (true)
        {
            Ensure(warm.Elapsed.TotalSeconds < 120, never());
            var sentAt = FidelityTime.StartNew();
            var sent = await Put(ctx, entry);
            Ensure(sent.FailedEntryCount == 0, failed(sent));
            while (!arrived() && sentAt.Elapsed.TotalSeconds < 15)
            {
                await receive();
            }

            if (arrived())
            {
                return sentAt.Elapsed.TotalSeconds;
            }
        }
    }
}
