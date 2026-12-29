// Translated from behavioral/events/check_exists_reads_a_dotted_key_as_a_path_and_withholds_case_variant_keys.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsEveryEventControl;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.exists-reads-a-dotted-key-as-a-path-and-withholds-case-variant-keys</summary>
[Category("AwsEvaluationSuite")]
public sealed class ExistsReadsADottedKeyAsAPathAndWithholdsCaseVariantKeys
{
    private const string Check = "exists-reads-a-dotted-key-as-a-path-and-withholds-case-variant-keys";
    private const string Slug = "exdot";
    private const string DetailType = "sim2real-config-sample";
    private const string Key = "sim.key";

    // label -> (detail fields beside the label, whether a leaf at the path sim -> key is present)
    private static readonly (string Label, string Fields, bool Held)[] Shapes =
    [
        ("nested-path", """{"sim": {"key": 1}}""", true),
        ("literal-dotted-key", """{"sim.key": 1}""", true),
        ("longer-dotted-key", """{"sim": {"key.x": 1}}""", false),
        ("outer-key-recased", """{"Sim": {"key": 1}}""", false),
        ("inner-key-recased", """{"sim": {"Key": 1}}""", false),
        ("literal-key-recased", """{"SIM.key": 1}""", false),
        ("parent-is-scalar", """{"sim": 1}""", false),
        ("absent", "{}", false),
    ];

    /// <summary>
    /// `exists` on a dotted pattern key "sim.key" reads it as the path sim -> key, so a nested or a
    /// literal dotted key satisfies it, while a recased key, a longer key or a scalar parent does not.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events.exists-reads-a-dotted-key-as-a-path-and-withholds-case-variant-keys")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var source = FidelityContext.UniqueName("sim2real.exdot.");
        var pattern = Pattern(source, exists: true);
        var absentPattern = Pattern(source, exists: false);

        var present = await Verdicts(ctx, pattern, source);
        var expected = Shapes.ToDictionary(s => s.Label, s => s.Held);
        Ensure(SameVerdicts(present, expected), $"TestEventPattern of exists:true on {Repr(Key)}: got {Repr(present)}, expected {Repr(expected)}");
        var missing = await Verdicts(ctx, absentPattern, source);
        var complement = Shapes.ToDictionary(s => s.Label, s => !s.Held);
        Ensure(SameVerdicts(missing, complement), $"TestEventPattern of exists:false on {Repr(Key)}: got {Repr(missing)}, expected {Repr(complement)}");

        var (bus, _) = await EventsRoutedQueues.NewBus(ctx, "sim2real-exdot-bus-", Check);
        var filtered = await OwnQueue(ctx, Check, Slug, "filtered");
        var absent = await OwnQueue(ctx, Check, Slug, "absent");
        var every = await OwnQueue(ctx, Check, Slug, "every");
        await WireRule(ctx, Check, Slug, bus, pattern, filtered);
        await WireRule(ctx, Check, Slug, bus, absentPattern, absent);

        // The source-only rule receives every event sent: the delivery control.
        await WireRule(ctx, Check, Slug, bus, SourceOnly(source), every);

        await SendInTens(ctx, Shapes.Select(s =>
        {
            var detail = Parse(s.Fields);
            detail["label"] = s.Label;
            return new PutEventsRequestEntry { EventBusName = bus, Source = source, DetailType = DetailType, Detail = Dumps(detail) };
        }));

        var labels = Shapes.Select(s => s.Label).ToHashSet();
        var admitted = Shapes.Where(s => s.Held).Select(s => s.Label).ToHashSet();
        var withheld = labels.Except(admitted).ToHashSet();
        var waitS = WaitSeconds(ctx);
        var began = FidelityTime.StartNew();
        var seenEvery = new HashSet<string>();
        var seenFiltered = new HashSet<string>();
        var seenAbsent = new HashSet<string>();
        while (!(labels.IsSubsetOf(seenEvery) && admitted.IsSubsetOf(seenFiltered) && withheld.IsSubsetOf(seenAbsent)))
        {
            if (began.Elapsed.TotalSeconds > waitS)
            {
                throw Fail(
                    $"after {Whole(waitS)} s the control queue lacked {Lacking(labels, seenEvery)}, " +
                    $"the exists:true queue lacked {Lacking(admitted, seenFiltered)} " +
                    $"and the exists:false queue lacked {Lacking(withheld, seenAbsent)}");
            }

            seenEvery.UnionWith(await TakeLabels(ctx, every));
            seenFiltered.UnionWith(await TakeLabels(ctx, filtered));
            seenAbsent.UnionWith(await TakeLabels(ctx, absent));
        }

        var latency = began.Elapsed.TotalSeconds;

        // A wrongly admitted event would arrive within the control's latency; hold three times that.
        var hold = FidelityTime.StartNew();
        while (hold.Elapsed.TotalSeconds < Math.Max(10.0, 3.0 * latency))
        {
            seenFiltered.UnionWith(await TakeLabels(ctx, filtered));
            seenAbsent.UnionWith(await TakeLabels(ctx, absent));
        }

        Ensure(
            seenFiltered.SetEquals(admitted),
            $"the exists:true rule delivered {Repr(Sorted(seenFiltered))}; expected exactly {Repr(Sorted(admitted))}");
        Ensure(
            seenAbsent.SetEquals(withheld),
            $"the exists:false rule delivered {Repr(Sorted(seenAbsent))}; expected exactly {Repr(Sorted(withheld))}");
    }

    private static string Pattern(string source, bool exists) => Dumps(new JsonObject
    {
        ["source"] = new JsonArray(source),
        ["detail"] = new JsonObject { [Key] = new JsonArray(new JsonObject { ["exists"] = exists }) },
    });

    private static async Task<Dictionary<string, bool>> Verdicts(FidelityContext ctx, string pattern, string source)
    {
        var verdicts = new Dictionary<string, bool>();
        foreach (var (label, fields, _) in Shapes)
        {
            verdicts[label] = await Matches(
                ctx, pattern, Envelope(ctx, "1f2e3d4c-5b6a-4798-8a9b-0c1d2e3f4a5b", source, DetailType, "2025-04-08T21:00:00Z", fields));
        }

        return verdicts;
    }
}
