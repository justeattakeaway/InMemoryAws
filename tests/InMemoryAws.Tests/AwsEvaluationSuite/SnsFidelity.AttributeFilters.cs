using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// The two delivery shapes of the v1.0.4 filter-policy checks (<c>sns__sqs</c>, group
/// <c>filter-policy</c>): a warm-up publish until the filtered queue is live, then reading an
/// unfiltered and a filtered queue together (<c>_until_live</c>, <c>_drain</c>); and collecting each
/// queue until its wanted labels arrived, then watching it for max(10 s, 3L) (<c>_collect</c>,
/// <c>_absent_for</c>).
/// </summary>
public static partial class SnsFidelity
{
    /// <summary><c>_drain</c> of the warm-up checks: bodies of one short receive (1 s), deleted with DeleteMessageBatch.</summary>
    public static async Task<List<string>> ShortDrain(FidelityContext ctx, string url) =>
        (await ReceiveAndDelete(ctx, url, waitSeconds: 1, batchDelete: true)).Select(m => m.Body).ToList();

    /// <summary>
    /// <c>_until_live</c>: publish an admitted value (<paramref name="publishWarm"/> gets the attempt,
    /// and labels its body <c>warm-{attempt}</c>) until the filtered queue receives one; 8 attempts,
    /// each read for 15 s.
    /// </summary>
    public static async Task UntilLive(FidelityContext ctx, string url, Func<int, Task> publishWarm)
    {
        ArgumentNullException.ThrowIfNull(publishWarm);
        for (var attempt = 0; attempt < 8; attempt++)
        {
            await publishWarm(attempt);
            var deadline = FidelityTime.StartNew();
            while (deadline.Elapsed < TimeSpan.FromSeconds(15))
            {
                if ((await ShortDrain(ctx, url)).Any(b => b.StartsWith("warm-", StringComparison.Ordinal)))
                {
                    return;
                }
            }
        }

        throw Fail("the filtered subscription never delivered an admitted warm-up publish");
    }

    /// <summary>
    /// After every case was published (the first at <paramref name="start"/>): read both queues until
    /// the unfiltered one holds every case (120 s), then the filtered one for max(10 s, 3L) more.
    /// Returns the case labels each received, warm-up publishes left out.
    /// </summary>
    public static async Task<(HashSet<string> Every, HashSet<string> Filtered)> EveryAndFiltered(
        FidelityContext ctx, FidelityStopwatch start, string everyUrl, string filteredUrl, IReadOnlyCollection<string> cases)
    {
        ArgumentNullException.ThrowIfNull(start);
        ArgumentNullException.ThrowIfNull(cases);
        var all = cases.ToHashSet();
        var every = new HashSet<string>();
        var filtered = new HashSet<string>();
        while (every.IsProperSubsetOf(all))
        {
            Ensure(start.Elapsed < TimeSpan.FromSeconds(120),
                $"the unfiltered queue received only {Py.Repr(SortedSet(every))} of {Py.Repr(SortedSet(all))}");
            every.UnionWith((await ShortDrain(ctx, everyUrl)).Where(b => !b.StartsWith("warm-", StringComparison.Ordinal)));
            filtered.UnionWith((await ShortDrain(ctx, filteredUrl)).Where(b => !b.StartsWith("warm-", StringComparison.Ordinal)));
        }

        var latency = start.Elapsed.TotalSeconds;

        // Withheld publishes are proven absent over a window derived from the control's latency.
        var hold = FidelityTime.StartNew();
        while (hold.Elapsed < TimeSpan.FromSeconds(Math.Max(10.0, 3 * latency)))
        {
            filtered.UnionWith((await ShortDrain(ctx, filteredUrl)).Where(b => !b.StartsWith("warm-", StringComparison.Ordinal)));
        }

        return (every, filtered);
    }

    /// <summary>
    /// <c>_drain</c> of the collecting checks: what one long poll (2 s) received, each message deleted
    /// as it is read, read through <paramref name="label"/> (the body when it is not given).
    /// </summary>
    public static async Task<List<string>> LongDrain(FidelityContext ctx, string url, Func<Message, string>? label = null) =>
        (await ReceiveAndDelete(ctx, url, waitSeconds: 2)).Select(label ?? (m => m.Body)).ToList();

    /// <summary><c>_collect</c>: (seconds, labels) once every label in <paramref name="want"/> has arrived; fails when the budget runs out.</summary>
    public static async Task<(double Seconds, List<string> Seen)> CollectLabels(
        FidelityContext ctx, string url, IReadOnlySet<string> want, Func<Message, string>? label = null, double budgetS = 90.0)
    {
        ArgumentNullException.ThrowIfNull(want);
        var start = FidelityTime.StartNew();
        var seen = new List<string>();
        while (!want.IsSubsetOf(seen))
        {
            if (start.Elapsed.TotalSeconds > budgetS)
            {
                throw Fail($"after {Py.Repr(budgetS)}s only {Py.Repr(SortedSet(seen))} of {Py.Repr(SortedSet(want))} arrived");
            }

            seen.AddRange(await LongDrain(ctx, url, label));
        }

        return (start.Elapsed.TotalSeconds, seen);
    }

    /// <summary><c>_absent_for</c>: everything the queue yields over max(10 s, 3L).</summary>
    public static async Task<List<string>> AbsentFor(FidelityContext ctx, string url, double latencyS, Func<Message, string>? label = null)
    {
        var deadline = FidelityTime.StartNew();
        var seen = new List<string>();
        while (deadline.Elapsed < TimeSpan.FromSeconds(Math.Max(10.0, 3.0 * latencyS)))
        {
            seen.AddRange(await LongDrain(ctx, url, label));
        }

        return seen;
    }
}
