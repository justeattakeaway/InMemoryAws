// Translated from behavioral/sns__sqs/check_number_attribute_numeric_equality_matches_every_spelling_of_the_value.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using SnsMessageAttributeValue = Amazon.SimpleNotificationService.Model.MessageAttributeValue;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.number-attribute-numeric-equality-matches-every-spelling-of-the-value</summary>
[Category("AwsEvaluationSuite")]
public sealed class NumberAttributeNumericEqualityMatchesEverySpellingOfTheValue
{
    private const string Check = "number-attribute-numeric-equality-matches-every-spelling-of-the-value";

    private static JsonObject Policy() =>
        new() { ["price"] = new JsonArray(new JsonObject { ["numeric"] = new JsonArray("=", 301.5) }) };

    // (attribute DataType, StringValue) -> whether `numeric =` must deliver it
    private static readonly ((string DataType, string Value) Case, bool Delivers)[] Cases =
    [
        (("Number", "301.5"), true),
        (("Number", "3.015e2"), true),
        (("Number", "301.50"), true),
        (("Number", "301.6"), false),
        (("String", "301.5"), false),
    ];

    /// <summary>
    /// <c>{"numeric": ["=", 301.5]}</c> delivers a Number attribute written 301.5, 3.015e2 or 301.50 and
    /// withholds Number 301.6 and a String attribute holding the same digits.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.number-attribute-numeric-equality-matches-every-spelling-of-the-value")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;

        var topicArn = await CreateTopic(ctx, "sim2real-xsvc-num-", Check);
        var (filteredUrl, filteredArn) = await CreateQueue(ctx, "sim2real-xsvc-num-f-", Check, topicArn);
        var (controlUrl, controlArn) = await CreateQueue(ctx, "sim2real-xsvc-num-c-", Check, topicArn);
        var filteredSub = await Subscribe(ctx, topicArn, filteredArn, new()
        {
            ["RawMessageDelivery"] = "true", ["FilterPolicy"] = Policy().ToJsonString(),
        });
        await Subscribe(ctx, topicArn, controlArn, new() { ["RawMessageDelivery"] = "true" });

        var kept = JsonNode.Parse((await sns.GetSubscriptionAttributesAsync(new GetSubscriptionAttributesRequest { SubscriptionArn = filteredSub }))
            .Attributes["FilterPolicy"]);
        Ensure(JsonNode.DeepEquals(kept, Policy()), $"the subscription kept FilterPolicy {ReprJson(kept)}, expected {ReprJson(Policy())}");

        await UntilLive(ctx, topicArn, filteredUrl, FidelityContext.UniqueName("warm-"));

        var sent = Cases.ToDictionary(_ => FidelityContext.UniqueName("p-"), c => c.Case);
        var delivers = Cases.ToDictionary(c => c.Case, c => c.Delivers);
        var wanted = sent.Where(kv => delivers[kv.Value]).Select(kv => kv.Key).ToHashSet();
        var t0 = FidelityTime.StartNew();
        foreach (var (marker, (dataType, value)) in sent)
        {
            await Send(ctx, topicArn, marker, dataType, value);
        }

        var markers = sent.Keys.ToHashSet();
        var onControl = new HashSet<string>();
        var onFiltered = new HashSet<string>();
        while (!onControl.SetEquals(markers) || !wanted.IsSubsetOf(onFiltered))
        {
            Ensure(t0.Elapsed.TotalSeconds <= 120,
                $"after 120 s: control {onControl.Count}/{markers.Count}, filtered " +
                $"{onFiltered.Intersect(wanted).Count()}/{wanted.Count} of the matching messages");
            onControl.UnionWith((await PollLabels(ctx, controlUrl)).Intersect(markers));
            onFiltered.UnionWith((await PollLabels(ctx, filteredUrl)).Intersect(markers));
        }

        var took = t0.Elapsed.TotalSeconds;

        // Keep reading for three times the control latency, so a late non-matching delivery is caught.
        var until = FidelityTime.StartNew();
        while (until.Elapsed < TimeSpan.FromSeconds(Math.Max(10.0, 3 * took)))
        {
            onFiltered.UnionWith((await PollLabels(ctx, filteredUrl)).Intersect(markers));
        }

        var got = Sorted(onFiltered.Select(m => sent[m]));
        var want = Sorted(Cases.Where(c => c.Delivers).Select(c => c.Case));
        Ensure(got.SequenceEqual(want), $"numeric = 301.5 delivered {Py.Repr(got)}; expected exactly {Py.Repr(want)}");
        Ensure(onControl.SetEquals(markers), $"the unfiltered subscription received {onControl.Count} of {markers.Count} messages");
    }

    private static List<(string, string)> Sorted(IEnumerable<(string DataType, string Value)> cases) =>
        cases.OrderBy(c => c.DataType, StringComparer.Ordinal).ThenBy(c => c.Value, StringComparer.Ordinal).ToList();

    private static Task Send(FidelityContext ctx, string topicArn, string marker, string dataType, string value) =>
        ctx.Sns.PublishAsync(new PublishRequest
        {
            TopicArn = topicArn, Message = marker,
            MessageAttributes = new() { ["price"] = new SnsMessageAttributeValue { DataType = dataType, StringValue = value } },
        });

    /// <summary>Send a matching warm-up until the filtered subscription has delivered one.</summary>
    private static async Task UntilLive(FidelityContext ctx, string topicArn, string url, string marker)
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            await Send(ctx, topicArn, marker, "Number", "301.5");
            var stop = FidelityTime.StartNew();
            while (stop.Elapsed < TimeSpan.FromSeconds(20))
            {
                if ((await PollLabels(ctx, url)).Contains(marker))
                {
                    return;
                }
            }
        }

        throw Fail("no matching warm-up message reached the filtered queue");
    }
}
