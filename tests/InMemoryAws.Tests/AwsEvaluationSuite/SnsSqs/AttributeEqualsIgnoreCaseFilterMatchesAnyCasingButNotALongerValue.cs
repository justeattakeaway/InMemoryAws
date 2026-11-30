// Translated from behavioral/sns__sqs/check_attribute_equals_ignore_case_filter_matches_any_casing_but_not_a_longer_value.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using SnsMessageAttributeValue = Amazon.SimpleNotificationService.Model.MessageAttributeValue;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.attribute-equals-ignore-case-filter-matches-any-casing-but-not-a-longer-value</summary>
[Category("AwsEvaluationSuite")]
public sealed class AttributeEqualsIgnoreCaseFilterMatchesAnyCasingButNotALongerValue
{
    private const string Check = "attribute-equals-ignore-case-filter-matches-any-casing-but-not-a-longer-value";

    private static readonly JsonObject Policy = new() { ["tier"] = new JsonArray(new JsonObject { ["equals-ignore-case"] = "Gold" }) };

    // (DataType, StringValue) of the `tier` attribute -> whether the filter must deliver it
    private static readonly ((string DataType, string Value) Send, bool Delivered)[] Sends =
    [
        (("String", "gold"), true),
        (("String", "GOLD"), true),
        (("String", "gOlD"), true),
        (("String.Array", "[\"silver\", \"GOLD\"]"), true),
        (("String", "golden"), false),
        (("String", "gold "), false),
        (("String.Array", "[\"silver\", \"bronze\"]"), false),
    ];

    /// <summary>
    /// <c>{"equals-ignore-case": "Gold"}</c> delivers gold, GOLD, gOlD and an array holding GOLD, and
    /// withholds golden, a trailing space and an array without it: case folds, length does not.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.attribute-equals-ignore-case-filter-matches-any-casing-but-not-a-longer-value")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;

        var topicArn = await CreateTopic(ctx, "sim2real-xsvc-eic-", Check);
        var (filteredUrl, filteredArn) = await CreateQueue(ctx, "sim2real-xsvc-eic-f-", Check, topicArn);
        var (controlUrl, controlArn) = await CreateQueue(ctx, "sim2real-xsvc-eic-c-", Check, topicArn);
        var sub = await Subscribe(ctx, topicArn, filteredArn, new() { ["RawMessageDelivery"] = "true", ["FilterPolicy"] = Policy.ToJsonString() });
        await Subscribe(ctx, topicArn, controlArn, new() { ["RawMessageDelivery"] = "true" });

        var echoed = JsonNode.Parse((await sns.GetSubscriptionAttributesAsync(new GetSubscriptionAttributesRequest { SubscriptionArn = sub })).Attributes["FilterPolicy"]);
        Ensure(JsonNode.DeepEquals(echoed, Policy), $"GetSubscriptionAttributes returned {echoed?.ToJsonString()}, expected {Policy.ToJsonString()}");

        await WaitLive(ctx, topicArn, filteredUrl, FidelityContext.UniqueName("warm-"));

        var caseOf = Sends.ToDictionary(_ => FidelityContext.UniqueName("t-"), s => s.Send);
        var should = caseOf.Where(c => Sends.First(s => s.Send == c.Value).Delivered).Select(c => c.Key).ToHashSet();
        var started = FidelityTime.StartNew();
        foreach (var (marker, (dataType, value)) in caseOf)
        {
            await Emit(ctx, topicArn, marker, dataType, value);
        }

        var seenControl = new HashSet<string>();
        var seenFiltered = new HashSet<string>();
        while (!seenControl.SetEquals(caseOf.Keys) || !should.IsSubsetOf(seenFiltered))
        {
            if (started.Elapsed > TimeSpan.FromSeconds(120))
            {
                throw Fail($"after 120 s: control {seenControl.Count}/{caseOf.Count}, filtered " +
                           $"{seenFiltered.Intersect(should).Count()}/{should.Count} of the matching messages");
            }

            seenControl.UnionWith((await Pull(ctx, controlUrl)).Where(caseOf.ContainsKey));
            seenFiltered.UnionWith((await Pull(ctx, filteredUrl)).Where(caseOf.ContainsKey));
        }

        var lag = started.Elapsed.TotalSeconds;

        // Go on reading for three control latencies so that a late non-match is not missed.
        var stopAt = FidelityTime.StartNew();
        while (stopAt.Elapsed < TimeSpan.FromSeconds(Math.Max(10.0, 3 * lag)))
        {
            seenFiltered.UnionWith((await Pull(ctx, filteredUrl)).Where(caseOf.ContainsKey));
        }

        var got = Sorted(seenFiltered.Select(m => caseOf[m]));
        var want = Sorted(Sends.Where(s => s.Delivered).Select(s => s.Send));
        Ensure(got.SequenceEqual(want), $"equals-ignore-case delivered {Py.Repr(got)}; expected exactly {Py.Repr(want)}");
        Ensure(seenControl.SetEquals(caseOf.Keys), $"the unfiltered subscription received {seenControl.Count} of {caseOf.Count} messages");
    }

    private static List<(string, string)> Sorted(IEnumerable<(string, string)> sends) =>
        sends.OrderBy(s => s.Item1, StringComparer.Ordinal).ThenBy(s => s.Item2, StringComparer.Ordinal).ToList();

    private static Task Emit(FidelityContext ctx, string topicArn, string marker, string dataType, string value) =>
        ctx.Sns.PublishAsync(new PublishRequest
        {
            TopicArn = topicArn, Message = marker,
            MessageAttributes = new() { ["tier"] = new SnsMessageAttributeValue { DataType = dataType, StringValue = value } },
        });

    /// <summary>Receive with a short long poll, delete the batch and return its bodies.</summary>
    private static async Task<HashSet<string>> Pull(FidelityContext ctx, string url) =>
        (await ReceiveAndDelete(ctx, url, waitSeconds: 2, batchDelete: true)).Select(m => m.Body).ToHashSet();

    /// <summary>Emit a matching warm-up until the filtered queue receives it.</summary>
    private static async Task WaitLive(FidelityContext ctx, string topicArn, string url, string marker)
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            await Emit(ctx, topicArn, marker, "String", "GoLd");
            var end = FidelityTime.StartNew();
            while (end.Elapsed < TimeSpan.FromSeconds(20))
            {
                if ((await Pull(ctx, url)).Contains(marker))
                {
                    return;
                }
            }
        }

        throw Fail("the filtered queue never received the matching warm-up message");
    }
}
