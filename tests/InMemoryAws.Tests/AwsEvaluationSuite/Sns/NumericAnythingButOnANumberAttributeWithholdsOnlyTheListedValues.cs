// Translated from behavioral/sns/check_numeric_anything_but_on_a_number_attribute_withholds_only_the_listed_values.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Globalization;
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using SnsMessageAttributeValue = Amazon.SimpleNotificationService.Model.MessageAttributeValue;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.numeric-anything-but-on-a-number-attribute-withholds-only-the-listed-values</summary>
[Category("AwsEvaluationSuite")]
public sealed class NumericAnythingButOnANumberAttributeWithholdsOnlyTheListedValues
{
    private const string Check = "numeric-anything-but-on-a-number-attribute-withholds-only-the-listed-values";

    // Number attribute value per publish label. 100 and 500 are listed; 1e2 is 100 spelled
    // in exponent form, and 100.1 and 101 sit beside a listed value without equalling it.
    private static readonly (string Label, string Price)[] Prices =
        [("p101", "101"), ("p100_1", "100.1"), ("p600", "600"), ("p100", "100"), ("p500", "500"), ("p1e2", "1e2")];

    private static readonly HashSet<string> Admitted = ["p101", "p100_1", "p600"];

    /// <summary>
    /// A numeric anything-but list on a Number attribute admits every value unequal to a listed
    /// number and withholds the listed ones, including a listed number written in exponent form.
    /// </summary>
    [Test]
    [DisplayName("sns.numeric-anything-but-on-a-number-attribute-withholds-only-the-listed-values")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var topic = await CreateTopic(ctx, "sim2real-sns-abnum-", Check);

        var (twinUrl, twinArn) = await CreateQueue(ctx, "sim2real-sns-abnum-all-", Check, topic);
        var (keptUrl, keptArn) = await CreateQueue(ctx, "sim2real-sns-abnum-flt-", Check, topic);
        var policy = JsonNode.Parse("""{"price": [{"anything-but": [100, 500]}]}""")!;
        await Subscribe(ctx, topic, twinArn, new() { ["RawMessageDelivery"] = "true" });
        var filtered = await Subscribe(ctx, topic, keptArn, new() { ["RawMessageDelivery"] = "true", ["FilterPolicy"] = PyDumps(policy) });

        var stored = await StoredFilterPolicy(ctx, filtered);
        Ensure(JsonNode.DeepEquals(stored, policy), $"the stored filter policy reads back as {ReprJson(stored)}, not {ReprJson(policy)}");

        var started = FidelityTime.StartNew();
        foreach (var (label, price) in Prices)
        {
            await sns.PublishAsync(new PublishRequest
            {
                TopicArn = topic, Message = label,
                MessageAttributes = new() { ["price"] = new SnsMessageAttributeValue { DataType = "Number", StringValue = price } },
            });
        }

        var allLabels = Prices.Select(p => p.Label).ToHashSet();
        var everything = await CollectUntil(ctx, twinUrl, allLabels, 90);
        var latency = started.Elapsed.TotalSeconds;
        var everythingSorted = SortedList(everything);
        Ensure(everythingSorted.SequenceEqual(SortedList(allLabels)),
            $"the unfiltered subscription must receive each publish once, got {Py.Repr(everythingSorted)}");

        var admitted = await CollectUntil(ctx, keptUrl, Admitted, 90);
        // Hold the queue past three times the twin's measured delivery time, so a late withheld
        // message is caught rather than missed by one read.
        var window = Math.Max(10.0, 3 * latency);
        var hold = FidelityTime.StartNew();
        while (hold.Elapsed < TimeSpan.FromSeconds(window))
        {
            admitted.AddRange(await DrainLabels(ctx, keptUrl));
        }

        var admittedSorted = SortedList(admitted);
        Ensure(admittedSorted.SequenceEqual(SortedList(Admitted)),
            $"anything-but [100, 500] must admit exactly {Py.Repr(SortedList(Admitted))} over a " +
            $"{window.ToString("F0", CultureInfo.InvariantCulture)}s hold, got {Py.Repr(admittedSorted)}");
    }

    private static List<string> SortedList(IEnumerable<string> items) => items.Order(StringComparer.Ordinal).ToList();

    /// <summary>Labels of every raw-delivered message one receive (1 s) returns, deleting each.</summary>
    private static async Task<List<string>> DrainLabels(FidelityContext ctx, string url) =>
        (await ReceiveAndDelete(ctx, url, waitSeconds: 1)).Select(m => m.Body).ToList();

    /// <summary>Labels received until every one in <paramref name="wanted"/> arrived; fails when the budget runs out.</summary>
    private static async Task<List<string>> CollectUntil(FidelityContext ctx, string url, HashSet<string> wanted, int budgetS)
    {
        var seen = new List<string>();
        var deadline = FidelityTime.StartNew();
        while (!wanted.IsSubsetOf(seen))
        {
            if (deadline.Elapsed > TimeSpan.FromSeconds(budgetS))
            {
                throw Fail($"waited {budgetS}s; still missing {Py.Repr(SortedList(wanted.Except(seen)))}, received {Py.Repr(SortedList(seen))}");
            }

            seen.AddRange(await DrainLabels(ctx, url));
        }

        return seen;
    }
}
