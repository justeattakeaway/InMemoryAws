// Translated from behavioral/sns__sqs/check_string_array_attribute_members_meet_prefix_and_numeric_policies_one_by_one.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using SnsMessageAttributeValue = Amazon.SimpleNotificationService.Model.MessageAttributeValue;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.string-array-attribute-members-meet-prefix-and-numeric-policies-one-by-one</summary>
[Category("AwsEvaluationSuite")]
public sealed class StringArrayAttributeMembersMeetPrefixAndNumericPoliciesOneByOne
{
    private const string Check = "string-array-attribute-members-meet-prefix-and-numeric-policies-one-by-one";

    private static readonly (string Role, string Policy)[] Policies =
    [
        ("prefix", """{"labels": [{"prefix": "ord"}]}"""),
        ("numeric", """{"sizes": [{"numeric": [">", 10]}]}"""),
    ];

    // label -> message attributes beyond the case label: (name, DataType, StringValue).
    private static readonly (string Label, (string Name, string DataType, string Value)[] Extra)[] Cases =
    [
        ("array-member-has-prefix", [("labels", "String.Array", """["misc", "order-7"]""")]),
        ("array-member-contains-prefix-inside", [("labels", "String.Array", """["misc", "border"]""")]),
        ("scalar-has-prefix", [("labels", "String", "ordinal")]),
        ("array-member-above-bound", [("sizes", "String.Array", "[3, 12]")]),
        ("array-members-at-or-below-bound", [("sizes", "String.Array", "[3, 10]")]),
        ("empty-arrays", [("labels", "String.Array", "[]"), ("sizes", "String.Array", "[]")]),
    ];

    private static readonly Dictionary<string, HashSet<string>> Expected = new()
    {
        ["prefix"] = ["array-member-has-prefix", "scalar-has-prefix"],
        ["numeric"] = ["array-member-above-bound"],
    };

    /// <summary>
    /// A String.Array attribute meets <c>prefix</c> and <c>numeric</c> member by member: ["misc","order-7"]
    /// and the scalar "ordinal" pass <c>prefix ord</c>, [3,12] passes <c>&gt; 10</c>, while "border", [3,10]
    /// and empty arrays are withheld.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.string-array-attribute-members-meet-prefix-and-numeric-policies-one-by-one")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var topicArn = await CreateTopic(ctx, "sim2real-xsvc-sarr-", Check);

        var urls = new Dictionary<string, string>();
        foreach (var (role, policy) in Policies)
        {
            var (url, arn) = await CreateQueue(ctx, $"sim2real-xsvc-sarr-{role[..3]}-", Check, topicArn);
            await Subscribe(ctx, topicArn, arn, new() { ["RawMessageDelivery"] = "true", ["FilterPolicy"] = policy });
            urls[role] = url;
        }

        var (controlUrl, controlArn) = await CreateQueue(ctx, "sim2real-xsvc-sarr-ctl-", Check, topicArn);
        await Subscribe(ctx, topicArn, controlArn, new() { ["RawMessageDelivery"] = "true" });

        foreach (var (label, extra) in Cases)
        {
            var attrs = new Dictionary<string, SnsMessageAttributeValue> { ["case"] = new() { DataType = "String", StringValue = label } };
            foreach (var (name, dataType, value) in extra)
            {
                attrs[name] = new SnsMessageAttributeValue { DataType = dataType, StringValue = value };
            }

            await sns.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = label, MessageAttributes = attrs });
        }

        var all = Cases.Select(c => c.Label).ToHashSet();
        var (latency, controlSeen) = await CollectLabels(ctx, controlUrl, all);
        Ensure(SortedSet(controlSeen).SequenceEqual(SortedSet(all)),
            $"the unfiltered subscription received {Py.Repr(SortedSet(controlSeen))}, expected every case");

        foreach (var (role, want) in Expected)
        {
            var (_, seen) = await CollectLabels(ctx, urls[role], want);
            seen.AddRange(await AbsentFor(ctx, urls[role], latency));
            var policy = Policies.Single(p => p.Role == role).Policy;
            Ensure(SortedSet(seen).SequenceEqual(SortedSet(want)),
                $"{role} policy {ReprJson(JsonNode.Parse(policy))} received {Py.Repr(SortedSet(seen))}, expected {Py.Repr(SortedSet(want))}");
        }
    }
}
