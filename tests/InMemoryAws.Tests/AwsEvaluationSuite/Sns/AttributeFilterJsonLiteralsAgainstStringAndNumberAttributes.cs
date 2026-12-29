// Translated from behavioral/sns/check_attribute_filter_json_literals_against_string_and_number_attributes.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsCheckSteps;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.attribute-filter-json-literals-against-string-and-number-attributes</summary>
[Category("AwsEvaluationSuite")]
public sealed class AttributeFilterJsonLiteralsAgainstStringAndNumberAttributes
{
    private const string Check = "attribute-filter-json-literals-against-string-and-number-attributes";

    // Each filter lists one bare JSON literal beside a plain string used to prove it live.
    private static readonly (string Key, string Literal)[] Literals = [("flag", "true"), ("count", "42"), ("nothing", "null")];

    private const string LiveValue = "live";

    /// <summary>
    /// In an attribute filter the bare literal 42 matches a Number attribute 42 but not the String
    /// "42", and true and null never match the String attributes "true" and "null".
    /// Reference: https://docs.aws.amazon.com/sns/latest/dg/subscription-filter-policy-constraints.html
    /// </summary>
    [Test]
    [DisplayName("sns.attribute-filter-json-literals-against-string-and-number-attributes")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var topicArn = await CreateTopicNamed(ctx, FidelityContext.UniqueName("sim2real-alit-topic-"), Check);
        Ensure(IsTopicArnWithPrefix(ctx, "sim2real-alit-topic-", topicArn),
            $"CreateTopic returned an ARN of an unexpected shape: {Py.Repr(ArnHead(topicArn))}");

        var (controlUrl, controlArn) = await CreateQueue(ctx, "sim2real-alit-all-", Check, topicArn);
        await SubscribeUuid(ctx, topicArn, controlArn, new() { ["RawMessageDelivery"] = "true" });
        var filtered = new Dictionary<string, string>();
        foreach (var (key, literal) in Literals)
        {
            var (url, arn) = await CreateQueue(ctx, $"sim2real-alit-{key}-", Check, topicArn);
            var policy = $$"""{"{{key}}": [{{literal}}, "{{LiveValue}}"]}""";
            var sub = await SubscribeUuid(ctx, topicArn, arn, new() { ["RawMessageDelivery"] = "true", ["FilterPolicy"] = policy });
            var stored = await SubscriptionAttribute(ctx, sub, "FilterPolicy");
            Ensure(SameJson(stored, policy), $"the {Py.Repr(key)} filter was stored as {Py.Repr(stored)}");
            filtered[key] = url;
        }

        async Task Publish(string body, string key, string dataType, string value) => await sns.PublishAsync(new PublishRequest
        {
            TopicArn = topicArn, Message = body,
            MessageAttributes = new() { [key] = new MessageAttributeValue { DataType = dataType, StringValue = value } },
        });

        // A String "live" attribute matches each filter; publish it until every filter has delivered one.
        var pending = filtered.Keys.ToHashSet();
        for (var round = 0; round < 8; round++)
        {
            foreach (var key in SortedSet(pending))
            {
                await Publish(FidelityContext.UniqueName($"live-{key}-"), key, "String", LiveValue);
            }

            var deadline = FidelityTime.StartNew();
            while (pending.Count > 0 && deadline.Elapsed < TimeSpan.FromSeconds(20))
            {
                foreach (var key in SortedSet(pending))
                {
                    if ((await TakeBodies(ctx, filtered[key])).Any(b => b.StartsWith($"live-{key}-", StringComparison.Ordinal)))
                    {
                        pending.Remove(key);
                    }
                }
            }

            if (pending.Count == 0)
            {
                break;
            }
        }

        Ensure(pending.Count == 0, $"filters {Py.Repr(SortedSet(pending))} never delivered a matching String attribute");

        var numberBody = FidelityContext.UniqueName("number-count-");
        var spelled = new Dictionary<string, string>
        {
            ["flag"] = FidelityContext.UniqueName("string-flag-"),
            ["count"] = FidelityContext.UniqueName("string-count-"),
            ["nothing"] = FidelityContext.UniqueName("string-nothing-"),
        };
        await Publish(numberBody, "count", "Number", "42");
        await Publish(spelled["flag"], "flag", "String", "true");
        await Publish(spelled["count"], "count", "String", "42");
        await Publish(spelled["nothing"], "nothing", "String", "null");

        var budget = Within(ctx, 10.0, 120.0, 60.0);
        var start = FidelityTime.StartNew();
        var controlSeen = new HashSet<string>();
        var seen = filtered.Keys.ToDictionary(key => key, _ => new HashSet<string>());
        HashSet<string> every = [numberBody, .. spelled.Values];
        while (!(every.IsSubsetOf(controlSeen) && seen["count"].Contains(numberBody)))
        {
            if (Past(start, budget))
            {
                throw Fail($"after {Seconds(budget)}s the unfiltered queue lacked {Py.Repr(SortedSet(every.Except(controlSeen)))}; the " +
                    $"count filter had {Py.Repr(SortedSet(seen["count"]))} and expected the Number 42 publish");
            }

            controlSeen.UnionWith(await TakeBodies(ctx, controlUrl));
            foreach (var (key, url) in filtered)
            {
                seen[key].UnionWith(await TakeBodies(ctx, url));
            }
        }

        var window = Math.Max(10.0, 3.0 * start.Elapsed.TotalSeconds);
        var hold = FidelityTime.StartNew();
        while (hold.Elapsed.TotalSeconds < window)
        {
            foreach (var (key, url) in filtered)
            {
                seen[key].UnionWith(await TakeBodies(ctx, url));
            }
        }

        foreach (var (key, literal) in Literals)
        {
            Ensure(!seen[key].Contains(spelled[key]),
                $"the filter listing the bare literal {literal} delivered a String " +
                $"attribute spelled the same; it received {Py.Repr(SortedSet(seen[key]))}");
        }
    }
}
