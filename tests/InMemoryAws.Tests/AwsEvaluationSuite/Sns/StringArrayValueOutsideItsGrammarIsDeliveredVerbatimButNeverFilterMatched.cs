// Translated from behavioral/sns/check_string_array_value_outside_its_grammar_is_delivered_verbatim_but_never_filter_matched.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SQS.Model;
using Amazon.SimpleNotificationService;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsShapedResources;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.string-array-value-outside-its-grammar-is-delivered-verbatim-but-never-filter-matched</summary>
[Category("AwsEvaluationSuite")]
public sealed class StringArrayValueOutsideItsGrammarIsDeliveredVerbatimButNeverFilterMatched
{
    private const string Tag = "sns-string-array-grammar";

    private const string Policy = """{"palette": ["amber"]}""";

    // Values that name "amber" and that a policy on "palette" therefore matches.
    private static readonly (string Label, string Value)[] Matched =
    [
        ("array", """["amber", 42, -0.5, true, false, null]"""),
        ("json-string", "\"amber\""),
    ];

    // Values that hold "amber" but are not an array of strings, numbers, booleans and null.
    private static readonly (string Label, string Value)[] Unmatched =
    [
        ("bare-word", "amber"),
        ("json-object", """{"colour": "amber"}"""),
        ("unclosed-array", """["amber", 42"""),
        ("nested-array", """[["amber"]]"""),
        ("array-of-objects", """[{"colour": "amber"}]"""),
    ];

    /// <summary>
    /// Publish accepts any String.Array value and hands it verbatim to an unfiltered subscriber, but
    /// a policy on the attribute matches only a JSON array of scalars or a JSON string naming the value.
    /// Reference: https://docs.aws.amazon.com/sns/latest/dg/sns-message-attributes.html
    /// </summary>
    [Test]
    [DisplayName("sns.string-array-value-outside-its-grammar-is-delivered-verbatim-but-never-filter-matched")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var topicArn = await CreateTopic(ctx, "sim2real-strarr-", Tag);

        var (plainUrl, plainArn) = await QueueFor(ctx, topicArn);
        await Subscribe(ctx, topicArn, plainArn, new() { ["RawMessageDelivery"] = "true" });
        var (filteredUrl, filteredArn) = await QueueFor(ctx, topicArn);
        await Subscribe(ctx, topicArn, filteredArn, new() { ["RawMessageDelivery"] = "true", ["FilterPolicy"] = Policy });

        var budget = TimeSpan.FromSeconds(BoundedWait(ctx, floor: 30.0, cap: 240.0, reserve: 90.0));
        var started = FidelityTime.StartNew();
        var plain = new Dictionary<string, Message>();
        var filtered = new Dictionary<string, Message>();

        // A new filter policy takes effect eventually: settle until a round's non-matching probe is
        // withheld while its matching twin arrives.
        double? latency = null;
        for (var attempt = 0; attempt < 10; attempt++)
        {
            var (grey, amber) = ($"probe-grey-{attempt}", $"probe-amber-{attempt}");
            await Publish(sns, topicArn, grey, """["grey"]""");
            var sent = FidelityTime.StartNew();
            await Publish(sns, topicArn, amber, """["amber"]""");
            while (!filtered.ContainsKey(amber))
            {
                Ensure(started.Elapsed < budget,
                    $"the matching probe never reached the filtered queue; it holds {Py.Repr(SortedSet(filtered.Keys))}");
                await Collect(ctx, filteredUrl, filtered);
            }

            var roundLatency = sent.Elapsed.TotalSeconds;
            var hold = FidelityTime.StartNew();
            while (hold.Elapsed < TimeSpan.FromSeconds(Math.Max(5.0, 2 * roundLatency)) && !filtered.ContainsKey(grey))
            {
                await Collect(ctx, filteredUrl, filtered);
            }

            if (!filtered.ContainsKey(grey))
            {
                latency = roundLatency;
                break;
            }
        }

        Ensure(latency is not null, $"the filter policy never withheld a non-matching probe: {Py.Repr(SortedSet(filtered.Keys))}");

        (string Label, string Value)[] cases = [.. Matched, .. Unmatched];
        foreach (var (label, value) in cases)
        {
            await Publish(sns, topicArn, $"case-{label}", value);
        }

        var wantPlain = cases.Select(c => $"case-{c.Label}").ToHashSet();
        var wantFiltered = Matched.Select(c => $"case-{c.Label}").ToHashSet();
        while (!(wantPlain.IsSubsetOf(plain.Keys) && wantFiltered.IsSubsetOf(filtered.Keys)))
        {
            Ensure(started.Elapsed < budget,
                $"unfiltered queue lacks {Py.Repr(SortedSet(wantPlain.Except(plain.Keys)))}; " +
                $"filtered queue lacks {Py.Repr(SortedSet(wantFiltered.Except(filtered.Keys)))}");
            await Collect(ctx, plainUrl, plain);
            await Collect(ctx, filteredUrl, filtered);
        }

        foreach (var (label, value) in cases)
        {
            var attr = plain[$"case-{label}"].MessageAttributes?.GetValueOrDefault("palette");
            var got = (attr?.DataType, attr?.StringValue);
            Ensure(got == ("String.Array", value),
                $"the {label} value reached the unfiltered queue as {Py.Repr(got)}, sent {Py.Repr(value)}");
        }

        var window = FidelityTime.StartNew();
        while (window.Elapsed < TimeSpan.FromSeconds(Math.Max(10.0, 3 * latency.Value)))
        {
            await Collect(ctx, filteredUrl, filtered);
        }

        var leaked = SortedSet(Unmatched.Select(c => $"case-{c.Label}").Where(filtered.ContainsKey));
        Ensure(leaked.Count == 0, $"the policy on 'palette' matched values outside the String.Array grammar: {Py.Repr(leaked)}");
    }

    /// <summary>A queue that only this topic may send to; its deletion is registered.</summary>
    private static async Task<(string Url, string Arn)> QueueFor(FidelityContext ctx, string topicArn)
    {
        var (url, arn) = await QueueNamed(ctx, FidelityContext.UniqueName("sim2real-strarr-q-"), Tag,
            gone: ["AWS.SimpleQueueService.NonExistentQueue"]);
        await AllowTopic(ctx, url, arn, topicArn);
        return (url, arn);
    }

    /// <summary>One short receive; each message is deleted and kept by body.</summary>
    private static async Task Collect(FidelityContext ctx, string url, Dictionary<string, Message> into)
    {
        foreach (var msg in await ReceiveAndDelete(ctx, url, waitSeconds: 1, messageAttributeNames: ["All"]))
        {
            into[msg.Body] = msg;
        }
    }

    private static Task Publish(AmazonSimpleNotificationServiceClient sns, string topicArn, string body, string value) =>
        sns.PublishAsync(new PublishRequest
        {
            TopicArn = topicArn, Message = body,
            MessageAttributes = new() { ["palette"] = new() { DataType = "String.Array", StringValue = value } },
        });
}
