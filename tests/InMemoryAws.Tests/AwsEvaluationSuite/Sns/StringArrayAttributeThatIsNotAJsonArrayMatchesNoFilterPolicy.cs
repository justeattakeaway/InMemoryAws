// Translated from behavioral/sns/check_string_array_attribute_that_is_not_a_json_array_matches_no_filter_policy.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsCheckSteps;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.string-array-attribute-that-is-not-a-json-array-matches-no-filter-policy</summary>
[Category("AwsEvaluationSuite")]
public sealed class StringArrayAttributeThatIsNotAJsonArrayMatchesNoFilterPolicy
{
    private const string Broken = "[\"red\", \"blue\"";

    private const string Intact = "[\"red\", \"blue\"]";

    /// <summary>
    /// A String.Array attribute whose value is not a JSON array is published and delivered as
    /// sent, yet neither a member nor an exists filter policy matches it; the intact array matches.
    /// Reference: https://docs.aws.amazon.com/sns/latest/dg/sns-message-attributes.html
    /// </summary>
    [Test]
    [DisplayName("sns.string-array-attribute-that-is-not-a-json-array-matches-no-filter-policy")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var topic = FidelityContext.UniqueName("sim2real-strarr-");
        var topicArn = await CreateTopicNamed(ctx, topic);
        Ensure(IsArnOf(ctx, "sns", topic, topicArn),
            $"CreateTopic must return the ARN of topic {Py.Repr(topic)} in this region and account, got {Py.Repr(topicArn)}");
        var openUrl = await FilteredQueue(ctx, topicArn, null);
        var memberUrl = await FilteredQueue(ctx, topicArn, """{"colour": ["red"]}""");
        var existsUrl = await FilteredQueue(ctx, topicArn, """{"colour": [{"exists": true}]}""");

        async Task<string> Publish(string message, string colour) => (await sns.PublishAsync(new PublishRequest
        {
            TopicArn = topicArn, Message = message,
            MessageAttributes = new() { ["colour"] = new() { DataType = "String.Array", StringValue = colour } },
        })).MessageId;

        var started = FidelityTime.StartNew();
        var brokenId = await Publish("broken", Broken);
        var intactId = await Publish("intact", Intact);
        Ensure(FullMatch(UuidPattern, brokenId) && FullMatch(UuidPattern, intactId),
            $"each Publish must return a UUID MessageId, got {Py.Repr((brokenId, intactId))}");
        Ensure(brokenId != intactId, $"the two publishes must return distinct MessageIds, both were {Py.Repr(brokenId)}");

        var budget = Math.Min(120.0, ctx.TimeLeftSeconds / 4);
        var delivered = await Until(ctx, openUrl, [brokenId, intactId], budget, "the unfiltered subscription must receive both messages");
        var latency = Math.Max(started.Elapsed.TotalSeconds, 1.0);
        var attr = delivered[brokenId]["MessageAttributes"]!["colour"]!.AsObject();
        var typeAndValue = (Get(attr, "Type"), Get(attr, "Value"));
        Ensure(typeAndValue == ("String.Array", Broken),
            "the unparsable array must be delivered with its declared type and text " +
            $"{Py.Repr(("String.Array", Broken))}, got {Py.Repr(typeAndValue)}");

        foreach (var (url, policy) in new[] { (memberUrl, "colour: [red]"), (existsUrl, "colour: exists") })
        {
            var got = await Until(ctx, url, [intactId], budget, $"the intact array must satisfy the {policy} policy");
            Ensure(!got.ContainsKey(brokenId), $"the unparsable array must not satisfy the {policy} policy, but it was delivered");
        }

        // Both filtered arms already delivered the intact twin; hold for 3x that latency more.
        var window = Math.Max(3.0 * latency, 15.0);
        var hold = FidelityTime.StartNew();
        var leaked = 0;
        while (hold.Elapsed.TotalSeconds < window)
        {
            foreach (var url in new[] { memberUrl, existsUrl })
            {
                leaked += (await Envelopes(ctx, url)).Count(e => Get(e, "MessageId") == brokenId);
            }
        }

        Ensure(leaked == 0,
            $"no filtered subscription may receive the unparsable array within {Seconds(window)}s, received {leaked} notification(s)");
    }

    /// <summary>URL of a new queue subscribed to the topic, under <paramref name="filterPolicy"/> when one is given.</summary>
    private static async Task<string> FilteredQueue(FidelityContext ctx, string topicArn, string? filterPolicy)
    {
        var (url, queueArn) = await QueueMustBeNamed(ctx, "sim2real-strarr-q-", topicArn);
        var subArn = await Subscribe(ctx, topicArn, queueArn, filterPolicy is null ? [] : new() { ["FilterPolicy"] = filterPolicy });
        Ensure(FullMatch($"{Regex.Escape(topicArn)}:{UuidPattern}", subArn),
            $"Subscribe must return the topic ARN followed by a subscription UUID, got {Py.Repr(subArn)}");
        return url;
    }

    /// <summary>Envelopes by MessageId, read until every wanted MessageId arrived; fails at the budget.</summary>
    private static async Task<Dictionary<string, JsonObject>> Until(
        FidelityContext ctx, string url, HashSet<string> wanted, double budgetS, string what)
    {
        var seen = new Dictionary<string, JsonObject>();
        var clock = FidelityTime.StartNew();
        while (!wanted.IsSubsetOf(seen.Keys))
        {
            if (Past(clock, budgetS))
            {
                throw Fail($"{what}: {wanted.Count(id => !seen.ContainsKey(id))} of {wanted.Count} notifications missing after {Seconds(budgetS)}s");
            }

            foreach (var envelope in await Envelopes(ctx, url))
            {
                seen[(string)envelope["MessageId"]!] = envelope;
            }
        }

        return seen;
    }
}
