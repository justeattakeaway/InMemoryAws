// Translated from behavioral/events/check_prefix_on_the_envelope_time_withholds_events_stamped_outside_the_named_hours.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Globalization;
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsEveryEventControl;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsRoutedQueues;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.prefix-on-the-envelope-time-withholds-events-stamped-outside-the-named-hours</summary>
[Category("AwsEvaluationSuite")]
public sealed class PrefixOnTheEnvelopeTimeWithholdsEventsStampedOutsideTheNamedHours
{
    private const string Check = "prefix-on-the-envelope-time-withholds-events-stamped-outside-the-named-hours";
    private const string Slug = "tmpfx";
    private const string DetailType = "sim2real-shift-sample";
    private const string Operand = "2024-02-29T1";

    // label -> (the event's time, whether it starts with the operand)
    private static readonly (string Label, string Stamp, bool Inside)[] Stamps =
    [
        ("ten-oclock", "2024-02-29T10:15:00Z", true),
        ("last-second-of-nineteen", "2024-02-29T19:59:59Z", true),
        ("hour-before", "2024-02-29T09:59:59Z", false),
        ("hour-after", "2024-02-29T20:00:00Z", false),
        ("next-day", "2024-03-01T10:15:00Z", false),
        ("previous-day", "2024-02-28T10:15:00Z", false),
        ("next-year", "2025-02-28T11:00:00Z", false),
    ];

    /// <summary>
    /// A `prefix` on the envelope `time` admits only events stamped within the hours it names and
    /// withholds the neighbouring hour, day and year, with the time PutEvents set delivered as sent.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events.prefix-on-the-envelope-time-withholds-events-stamped-outside-the-named-hours")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var source = FidelityContext.UniqueName("sim2real.tmpfx.");
        var pattern = Dumps(new JsonObject { ["source"] = new JsonArray(source), ["time"] = new JsonArray(new JsonObject { ["prefix"] = Operand }) });

        var verdicts = new Dictionary<string, bool>();
        foreach (var (label, stamp, _) in Stamps)
        {
            verdicts[label] = await Matches(ctx, pattern, Envelope(ctx, "7e8f9a0b-1c2d-4e3f-9a4b-5c6d7e8f9a0b", source, DetailType, stamp, "{}"));
        }

        var expected = Stamps.ToDictionary(s => s.Label, s => s.Inside);
        Ensure(SameVerdicts(verdicts, expected), $"TestEventPattern verdicts for prefix {Repr(Operand)}: got {Repr(verdicts)}, expected {Repr(expected)}");

        var (bus, _) = await NewBus(ctx, "sim2real-tmpfx-bus-", Check);
        var filtered = await OwnQueue(ctx, Check, Slug, "filtered");
        var every = await OwnQueue(ctx, Check, Slug, "every");
        await WireRule(ctx, Check, Slug, bus, pattern, filtered);

        // The source-only rule receives every event sent: the delivery control.
        await WireRule(ctx, Check, Slug, bus, SourceOnly(source), every);

        await SendInTens(ctx, Stamps.Select(s => new PutEventsRequestEntry
        {
            EventBusName = bus,
            Source = source,
            DetailType = DetailType,
            Time = Instant(s.Stamp),
            Detail = Dumps(new JsonObject { ["label"] = s.Label }),
        }));

        var labels = Stamps.Select(s => s.Label).ToHashSet();
        var admitted = Stamps.Where(s => s.Inside).Select(s => s.Label).ToHashSet();
        var waitS = WaitSeconds(ctx);
        var began = FidelityTime.StartNew();
        var seenEvery = new Dictionary<string, string>();
        var seenFiltered = new Dictionary<string, string>();
        while (!(labels.IsSubsetOf(seenEvery.Keys) && admitted.IsSubsetOf(seenFiltered.Keys)))
        {
            if (began.Elapsed.TotalSeconds > waitS)
            {
                throw Fail(
                    $"after {Whole(waitS)} s the control queue lacked {Lacking(labels, seenEvery.Keys)} " +
                    $"and the filtered queue lacked {Lacking(admitted, seenFiltered.Keys)}");
            }

            await Take(ctx, every, seenEvery);
            await Take(ctx, filtered, seenFiltered);
        }

        var latency = began.Elapsed.TotalSeconds;

        // A wrongly admitted event would arrive within the control's latency; hold three times that.
        var hold = FidelityTime.StartNew();
        while (hold.Elapsed.TotalSeconds < Math.Max(10.0, 3.0 * latency))
        {
            await Take(ctx, filtered, seenFiltered);
        }

        var sentStamps = Stamps.ToDictionary(s => s.Label, s => s.Stamp);
        Ensure(
            seenEvery.Count == sentStamps.Count && seenEvery.All(kv => sentStamps.TryGetValue(kv.Key, out var stamp) && stamp == kv.Value),
            $"the control queue's events carried times {Repr(seenEvery)}; PutEvents set {Repr(sentStamps)}");
        Ensure(
            admitted.SetEquals(seenFiltered.Keys),
            $"the rule delivered {Repr(Sorted(seenFiltered.Keys))}; expected exactly {Repr(Sorted(admitted))}");
    }

    /// <summary>Adds label to delivered time for the events one receive returns; each is deleted once read.</summary>
    private static async Task Take(FidelityContext ctx, Queue queue, Dictionary<string, string> into)
    {
        foreach (var envelope in await Pull(ctx, queue.Url, 1))
        {
            into[DetailText(envelope, "label")] = envelope["time"]!.GetValue<string>();
        }
    }

    private static DateTime Instant(string stamp) =>
        DateTime.ParseExact(stamp, "yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
}
