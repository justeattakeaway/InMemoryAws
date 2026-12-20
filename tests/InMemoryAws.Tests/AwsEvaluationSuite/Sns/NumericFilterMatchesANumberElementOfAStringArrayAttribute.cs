// Translated from behavioral/sns/check_numeric_filter_matches_a_number_element_of_a_string_array_attribute.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Globalization;
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using SnsMessageAttributeValue = Amazon.SimpleNotificationService.Model.MessageAttributeValue;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.numeric-filter-matches-a-number-element-of-a-string-array-attribute</summary>
[Category("AwsEvaluationSuite")]
public sealed class NumericFilterMatchesANumberElementOfAStringArrayAttribute
{
    private const string Check = "numeric-filter-matches-a-number-element-of-a-string-array-attribute";

    // (DataType, StringValue) of the "level" attribute per publish label, against level > 10.
    private static readonly (string Label, string DataType, string Value)[] Levels =
    [
        ("array_one_above", "String.Array", "[5, 20]"),
        ("array_float_above", "String.Array", """["low", 10.5]"""),
        ("array_all_below", "String.Array", "[5, 6]"),
        ("array_quoted_number", "String.Array", """["20"]"""),
        ("array_at_bound", "String.Array", "[10]"),
        ("number_above", "Number", "20"),
    ];

    private static readonly HashSet<string> Admitted = ["array_one_above", "array_float_above", "number_above"];

    /// <summary>
    /// A numeric filter admits a String.Array attribute when one unquoted number in the array
    /// satisfies it, and withholds arrays whose numbers miss it or whose only match is a quoted string.
    /// </summary>
    [Test]
    [DisplayName("sns.numeric-filter-matches-a-number-element-of-a-string-array-attribute")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var topic = await CreateTopic(ctx, "sim2real-sns-numarr-", Check);

        var (allUrl, allArn) = await CreateQueue(ctx, "sim2real-sns-numarr-all-", Check, topic);
        var (fltUrl, fltArn) = await CreateQueue(ctx, "sim2real-sns-numarr-flt-", Check, topic);
        var policy = JsonNode.Parse("""{"level": [{"numeric": [">", 10]}]}""")!;
        await Subscribe(ctx, topic, allArn, new() { ["RawMessageDelivery"] = "true" });
        var filteredSub = await Subscribe(ctx, topic, fltArn, new() { ["RawMessageDelivery"] = "true", ["FilterPolicy"] = PyDumps(policy) });
        var readBack = await StoredFilterPolicy(ctx, filteredSub);
        Ensure(JsonNode.DeepEquals(readBack, policy), $"the filter policy reads back as {ReprJson(readBack)}, not {ReprJson(policy)}");

        var t0 = FidelityTime.StartNew();
        foreach (var (label, dataType, value) in Levels)
        {
            await sns.PublishAsync(new PublishRequest
            {
                TopicArn = topic, Message = label,
                MessageAttributes = new() { ["level"] = new SnsMessageAttributeValue { DataType = dataType, StringValue = value } },
            });
        }

        var allLabels = Levels.Select(l => l.Label).ToHashSet();
        var control = await AwaitBodies(ctx, allUrl, allLabels, 90);
        var latency = t0.Elapsed.TotalSeconds;
        Ensure(SortedList(control).SequenceEqual(SortedList(allLabels)),
            $"the unfiltered subscription must get every publish once, got {Py.Repr(SortedList(control))}");

        var matched = await AwaitBodies(ctx, fltUrl, Admitted, 90);
        // Keep reading past three times the control's delivery time so a late non-match is caught.
        var holdS = Math.Max(10.0, 3 * latency);
        var stop = FidelityTime.StartNew();
        while (stop.Elapsed < TimeSpan.FromSeconds(holdS))
        {
            matched.AddRange(await ReceiveBodies(ctx, fltUrl));
        }

        Ensure(SortedList(matched).SequenceEqual(SortedList(Admitted)),
            $"level > 10 must admit exactly {Py.Repr(SortedList(Admitted))} over a " +
            $"{holdS.ToString("F0", CultureInfo.InvariantCulture)}s hold, got {Py.Repr(SortedList(matched))}");
    }

    private static List<string> SortedList(IEnumerable<string> items) => items.Order(StringComparer.Ordinal).ToList();

    /// <summary>Raw bodies of one receive (1 s), each deleted once read.</summary>
    private static async Task<List<string>> ReceiveBodies(FidelityContext ctx, string url) =>
        (await ReceiveAndDelete(ctx, url, waitSeconds: 1)).Select(m => m.Body).ToList();

    /// <summary>Bodies read until <paramref name="expected"/> is a subset; a budget overrun fails naming what is missing.</summary>
    private static async Task<List<string>> AwaitBodies(FidelityContext ctx, string url, HashSet<string> expected, int budgetS)
    {
        var got = new List<string>();
        var giveUp = FidelityTime.StartNew();
        while (!expected.IsSubsetOf(got))
        {
            if (giveUp.Elapsed > TimeSpan.FromSeconds(budgetS))
            {
                throw Fail($"after {budgetS}s still missing {Py.Repr(SortedList(expected.Except(got)))}; received {Py.Repr(SortedList(got))}");
            }

            got.AddRange(await ReceiveBodies(ctx, url));
        }

        return got;
    }
}
