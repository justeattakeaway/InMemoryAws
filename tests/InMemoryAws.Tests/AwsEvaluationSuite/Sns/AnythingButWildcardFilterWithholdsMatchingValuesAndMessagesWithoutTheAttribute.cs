// Translated from behavioral/sns/check_anything_but_wildcard_filter_withholds_matching_values_and_messages_without_the_attribute.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.anything-but-wildcard-filter-withholds-matching-values-and-messages-without-the-attribute</summary>
[Category("AwsEvaluationSuite")]
public sealed class AnythingButWildcardFilterWithholdsMatchingValuesAndMessagesWithoutTheAttribute
{
    private const string Check = "anything-but-wildcard-filter-withholds-matching-values-and-messages-without-the-attribute";

    private static readonly JsonNode Policy = JsonNode.Parse("""{"host": [{"anything-but": {"wildcard": "*.staging.example.com"}}]}""")!;

    /// <summary>
    /// An anything-but wildcard policy delivers values the pattern does not match, including a
    /// near miss without the leading label, and withholds matches and messages lacking the key.
    /// </summary>
    [Test]
    [DisplayName("sns.anything-but-wildcard-filter-withholds-matching-values-and-messages-without-the-attribute")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var topicArn = await CreateTopic(ctx, "sim2real-abw-t-", Check);
        var (filteredUrl, filteredArn) = await CreateQueue(ctx, "sim2real-abw-q-", Check, topicArn);
        var (controlUrl, controlArn) = await CreateQueue(ctx, "sim2real-abw-q-", Check, topicArn);

        foreach (var (endpoint, attrs) in new (string, Dictionary<string, string>)[]
                 {
                     (filteredArn, new Dictionary<string, string> { ["FilterPolicy"] = PyDumps(Policy) }),
                     (controlArn, new Dictionary<string, string>()),
                 })
        {
            await Subscribe(ctx, topicArn, endpoint, attrs);
        }

        (string Text, string? Host)[] published =
        [
            ("deep-match", "api.eu.staging.example.com"),
            ("match", "api.staging.example.com"),
            ("no-leading-label", "staging.example.com"),
            ("other-env", "api.prod.example.com"),
            ("absent", null),
        ];
        foreach (var (text, host) in published)
        {
            var request = new PublishRequest { TopicArn = topicArn, Message = text };
            if (host is not null)
            {
                request.MessageAttributes = new() { ["host"] = StringAttribute(host) };
            }

            await sns.PublishAsync(request);
        }

        var publishedSorted = published.Select(p => p.Text).Order(StringComparer.Ordinal).ToList();

        // The unfiltered twin receives every publish; its latency bounds the filtered wait.
        var control = new List<string>();
        var started = FidelityTime.StartNew();
        while (control.Count < published.Length && started.Elapsed < TimeSpan.FromSeconds(90))
        {
            control.AddRange(await EnvelopeMessages(ctx, controlUrl));
        }

        var controlSorted = control.Order(StringComparer.Ordinal).ToList();
        Ensure(controlSorted.SequenceEqual(publishedSorted),
            $"the unfiltered subscription got {Py.Repr(controlSorted)}, expected {Py.Repr(publishedSorted)}");
        var latency = started.Elapsed;

        List<string> want = ["no-leading-label", "other-env"];
        var seen = new List<string>();
        var settleWatch = FidelityTime.StartNew();
        var settle = TimeSpan.FromSeconds(Math.Max(10.0, 3 * latency.TotalSeconds));
        while (settleWatch.Elapsed < settle ||
               (!seen.Order(StringComparer.Ordinal).SequenceEqual(want) && settleWatch.Elapsed < settle + TimeSpan.FromSeconds(30)))
        {
            seen.AddRange(await EnvelopeMessages(ctx, filteredUrl));
        }

        var seenSorted = seen.Order(StringComparer.Ordinal).ToList();
        Ensure(seenSorted.SequenceEqual(want),
            $"the anything-but wildcard subscription got {Py.Repr(seenSorted)}, expected {Py.Repr(want)}");
        await AssertEnvelopeQueueDrained(ctx, filteredUrl, "the anything-but wildcard subscription");
    }
}
