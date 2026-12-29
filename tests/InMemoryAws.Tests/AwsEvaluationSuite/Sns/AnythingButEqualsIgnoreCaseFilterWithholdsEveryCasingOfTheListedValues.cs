// Translated from behavioral/sns/check_anything_but_equals_ignore_case_filter_withholds_every_casing_of_the_listed_values.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsCheckSteps;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.anything-but-equals-ignore-case-filter-withholds-every-casing-of-the-listed-values</summary>
[Category("AwsEvaluationSuite")]
public sealed class AnythingButEqualsIgnoreCaseFilterWithholdsEveryCasingOfTheListedValues
{
    private const string Check = "anything-but-equals-ignore-case-filter-withholds-every-casing-of-the-listed-values";

    private const string Policy = """{"tier": [{"anything-but": {"equals-ignore-case": ["gold", "silver"]}}]}""";

    // Tier value per probe, and whether the policy admits it.
    private static readonly (string Probe, string Tier, bool Admitted)[] Probes =
    [
        ("upper-gold", "GOLD", false),
        ("mixed-silver", "SiLvEr", false),
        ("exact-gold", "gold", false),
        ("other", "bronze", true),
        ("longer", "golden", true),
        ("padded", " gold", true),
    ];

    /// <summary>
    /// An anything-but equals-ignore-case attribute filter withholds every casing of its listed
    /// values and admits any other value, a longer word or a padded one included.
    /// Reference: https://docs.aws.amazon.com/sns/latest/dg/string-value-matching.html
    /// </summary>
    [Test]
    [DisplayName("sns.anything-but-equals-ignore-case-filter-withholds-every-casing-of-the-listed-values")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var topicArn = await CreateTopicNamed(ctx, FidelityContext.UniqueName("sim2real-abic-"), Check);
        Ensure(topicArn.StartsWith($"arn:aws:sns:{ctx.Region}:{ctx.Account}:sim2real-abic-", StringComparison.Ordinal),
            $"unexpected topic ARN shape {Py.Repr(topicArn)}");
        var (url, queueArn) = await CreateQueue(ctx, "sim2real-abic-q-", Check, topicArn);
        var subArn = (await sns.SubscribeAsync(new SubscribeRequest
        {
            TopicArn = topicArn, Protocol = "sqs", Endpoint = queueArn,
            Attributes = new() { ["FilterPolicy"] = Policy }, ReturnSubscriptionArn = true,
        })).SubscriptionArn;
        Ensure(subArn.StartsWith($"{topicArn}:", StringComparison.Ordinal), $"subscription ARN {Py.Repr(subArn)} is not under the topic");
        var stored = await SubscriptionAttribute(ctx, subArn, "FilterPolicy");
        Ensure(SameJson(stored, Policy), $"stored FilterPolicy {Py.Repr(stored)} differs from the submitted {ReprJson(JsonNode.Parse(Policy))}");

        async Task Publish(string probe, string? tier) => await sns.PublishAsync(new PublishRequest
        {
            TopicArn = topicArn, Message = PyDumps(new JsonObject { ["probe"] = probe }),
            MessageAttributes = tier is null ? [] : new() { ["tier"] = StringAttribute(tier) },
        });

        // Warm the subscription with an admitted value until one copy arrives.
        var seen = new HashSet<string>();
        var warmed = false;
        for (var attempt = 0; attempt < 10; attempt++)
        {
            await Publish($"warm-{attempt}", "copper");
            var deadline = FidelityTime.StartNew();
            while (deadline.Elapsed < TimeSpan.FromSeconds(10) && !warmed)
            {
                warmed = (await ReadProbes(ctx, url)).Any(p => p.StartsWith("warm-", StringComparison.Ordinal));
            }

            if (warmed)
            {
                break;
            }
        }

        Ensure(warmed, "no warm-up notification with an admitted tier reached the queue");

        foreach (var (probe, tier, _) in Probes)
        {
            await Publish(probe, tier);
        }

        await Publish("absent-attribute", null);

        var admitted = Probes.Where(p => p.Admitted).Select(p => p.Probe).ToHashSet();
        var start = FidelityTime.StartNew();
        var cap = Within(ctx, 20.0, 120.0, 60);
        while (!admitted.IsSubsetOf(seen))
        {
            Ensure(start.Elapsed.TotalSeconds < cap,
                $"admitted probes {Py.Repr(SortedSet(admitted.Except(seen)))} never arrived; got {Py.Repr(SortedSet(seen))}");
            seen.UnionWith(await ReadProbes(ctx, url));
        }

        var latency = start.Elapsed.TotalSeconds;

        // Hold the withheld probes' absence for three times the admitted probes' delivery latency.
        var window = FidelityTime.StartNew();
        while (window.Elapsed.TotalSeconds < Math.Max(10.0, 3 * latency))
        {
            seen.UnionWith(await ReadProbes(ctx, url));
        }

        // The queue's counters see a copy still delayed or not yet visible to a receive.
        var depth = await QueueCounters(ctx, url);
        for (var i = 0; i < 10 && depth.Values.Any(v => v != 0); i++)
        {
            seen.UnionWith(await ReadProbes(ctx, url));
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
            depth = await QueueCounters(ctx, url);
        }

        var delivered = seen.Where(p => !p.StartsWith("warm-", StringComparison.Ordinal)).ToHashSet();
        Ensure(delivered.SetEquals(admitted),
            $"delivered probes {Py.Repr(SortedSet(delivered))}, expected exactly {Py.Repr(SortedSet(admitted))}");
        Ensure(depth.Values.All(v => v == 0), $"the queue still counts undelivered copies: {Py.Repr(depth)}");
    }

    /// <summary>The probe names of one receive's notifications, each deleted.</summary>
    private static async Task<List<string>> ReadProbes(FidelityContext ctx, string url) =>
        (await EnvelopeMessages(ctx, url, waitSeconds: 1)).Select(m => (string)JsonNode.Parse(m)!["probe"]!).ToList();
}
