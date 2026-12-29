// Translated from behavioral/sns/check_suffix_equals_ignore_case_filter_admits_any_casing_of_the_ending_only.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Globalization;
using System.Text.Json.Nodes;
using Amazon.SQS.Model;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsShapedResources;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.suffix-equals-ignore-case-filter-admits-any-casing-of-the-ending-only</summary>
[Category("AwsEvaluationSuite")]
public sealed class SuffixEqualsIgnoreCaseFilterAdmitsAnyCasingOfTheEndingOnly
{
    private const string Check = "suffix-equals-ignore-case-filter-admits-any-casing-of-the-ending-only";

    private const string Policy = """{"host": [{"suffix": {"equals-ignore-case": ".Example.COM"}}]}""";

    // host value per probe -> whether the policy admits it
    private static readonly (string Probe, string Host, bool Admitted)[] Probes =
    [
        ("lower", "api.example.com", true),
        ("upper", "WWW.EXAMPLE.COM", true),
        ("bare", ".example.com", true),
        ("inner", "example.com.test", false),
        ("no-dot", "myexample.com", false),
        ("trailing-space", "api.example.com ", false),
    ];

    private static readonly string[] DepthNames =
        ["ApproximateNumberOfMessages", "ApproximateNumberOfMessagesNotVisible", "ApproximateNumberOfMessagesDelayed"];

    /// <summary>
    /// A suffix filter wrapping equals-ignore-case admits a value ending in the suffix in any
    /// casing and withholds a value holding it elsewhere, or not quite at its end.
    /// Reference: https://docs.aws.amazon.com/sns/latest/dg/string-value-matching.html
    /// </summary>
    [Test]
    [DisplayName("sns.suffix-equals-ignore-case-filter-admits-any-casing-of-the-ending-only")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var topicArn = await TopicNamed(ctx, FidelityContext.UniqueName("sim2real-sfic-"), Check, gone: []);
        Ensure(topicArn.StartsWith($"arn:aws:sns:{ctx.Region}:{ctx.Account}:sim2real-sfic-", StringComparison.Ordinal),
            $"unexpected topic ARN shape {Py.Repr(topicArn)}");

        var (url, queueArn) = await CreateQueue(ctx, "sim2real-sfic-q-", Check, topicArn);
        var subArn = (await sns.SubscribeAsync(new SubscribeRequest
        {
            TopicArn = topicArn, Protocol = "sqs", Endpoint = queueArn, ReturnSubscriptionArn = true,
            Attributes = new() { ["FilterPolicy"] = Policy },
        })).SubscriptionArn;
        Ensure(subArn.StartsWith($"{topicArn}:", StringComparison.Ordinal), $"subscription ARN {Py.Repr(subArn)} is not under the topic");

        var stored = (await SubscriptionAttributes(ctx, subArn)).GetValueOrDefault("FilterPolicy");
        Ensure(stored is not null && JsonNode.DeepEquals(JsonNode.Parse(stored), JsonNode.Parse(Policy)),
            $"stored FilterPolicy {Py.Repr(stored)} differs from the submitted {ReprJson(JsonNode.Parse(Policy))}");

        async Task Publish(string probe, string? host) => await sns.PublishAsync(new PublishRequest
        {
            TopicArn = topicArn, Message = $"{{\"probe\": \"{probe}\"}}",
            MessageAttributes = host is null ? [] : new() { ["host"] = StringAttribute(host) },
        });

        // Warm the subscription with an admitted value until one copy arrives.
        var received = new List<string>();
        var warmed = false;
        for (var attempt = 0; attempt < 10; attempt++)
        {
            await Publish($"warm-{attempt}", "warm.EXAMPLE.com");
            var deadline = FidelityTime.StartNew();
            while (deadline.Elapsed < TimeSpan.FromSeconds(10) && !warmed)
            {
                received.AddRange(await DrainProbes(ctx, url));
                warmed = received.Any(r => r.StartsWith("warm-", StringComparison.Ordinal));
            }

            if (warmed)
            {
                break;
            }
        }

        Ensure(warmed, "no warm-up notification with an admitted host reached the queue");

        foreach (var (probe, host, _) in Probes)
        {
            await Publish(probe, host);
        }

        await Publish("absent-attribute", null);
        var admitted = Probes.Where(p => p.Admitted).Select(p => p.Probe).ToHashSet();

        var start = FidelityTime.StartNew();
        var cap = BoundedWait(ctx, floor: 20.0, cap: 120.0, reserve: 60);
        var seen = new HashSet<string>();
        while (!admitted.IsSubsetOf(seen))
        {
            Ensure(start.Elapsed.TotalSeconds < cap,
                $"admitted probes {Py.Repr(SortedSet(admitted.Except(seen)))} never arrived; got {Py.Repr(SortedSet(seen))}");
            seen.UnionWith(await DrainProbes(ctx, url));
        }

        var latency = start.Elapsed.TotalSeconds;

        // Hold the withheld probes' absence for three times the admitted probes' delivery latency.
        var window = FidelityTime.StartNew();
        while (window.Elapsed < TimeSpan.FromSeconds(Math.Max(10.0, 3 * latency)))
        {
            seen.UnionWith(await DrainProbes(ctx, url));
        }

        // The queue's counters see a copy still delayed or not yet visible to a receive.
        var depth = await QueueDepth(ctx, url);
        for (var i = 0; i < 10; i++)
        {
            if (depth.Values.All(v => v == 0))
            {
                break;
            }

            seen.UnionWith(await DrainProbes(ctx, url));
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
            depth = await QueueDepth(ctx, url);
        }

        var delivered = seen.Where(p => !p.StartsWith("warm-", StringComparison.Ordinal)).ToHashSet();
        Ensure(delivered.SetEquals(admitted),
            $"delivered probes {Py.Repr(SortedSet(delivered))}, expected exactly {Py.Repr(SortedSet(admitted))}");
        Ensure(depth.Values.All(v => v == 0), $"the queue still counts undelivered copies: {Py.Repr(depth)}");
    }

    /// <summary>Receive one batch, delete it, and return each delivered notification's probe.</summary>
    private static async Task<List<string>> DrainProbes(FidelityContext ctx, string url) =>
        (await EnvelopeMessages(ctx, url, waitSeconds: 1)).Select(m => (string)JsonNode.Parse(m)!["probe"]!).ToList();

    /// <summary>The queue's own visible, in-flight and delayed message counters.</summary>
    private static async Task<Dictionary<string, int>> QueueDepth(FidelityContext ctx, string url)
    {
        var attrs = (await ctx.Sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = [.. DepthNames] })).Attributes;
        return DepthNames.ToDictionary(name => name, name => int.Parse(attrs[name], CultureInfo.InvariantCulture));
    }
}
