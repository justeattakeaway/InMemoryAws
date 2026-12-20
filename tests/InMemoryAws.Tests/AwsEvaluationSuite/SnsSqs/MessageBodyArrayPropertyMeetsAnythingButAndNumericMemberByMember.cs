// Translated from behavioral/sns__sqs/check_message_body_array_property_meets_anything_but_and_numeric_member_by_member.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.message-body-array-property-meets-anything-but-and-numeric-member-by-member</summary>
[Category("AwsEvaluationSuite")]
public sealed class MessageBodyArrayPropertyMeetsAnythingButAndNumericMemberByMember
{
    private const string Check = "message-body-array-property-meets-anything-but-and-numeric-member-by-member";

    private static readonly (string Role, string Policy)[] Policies =
    [
        ("anything-but", """{"interests": [{"anything-but": ["rugby", "tennis"]}]}"""),
        ("numeric", """{"scores": [{"numeric": [">=", 90]}]}"""),
    ];

    // label -> the JSON body properties published beside the label (as json.dumps writes them).
    private static readonly (string Label, string Props)[] Cases =
    [
        ("one-unlisted-member", "\"interests\": [\"rugby\", \"baseball\"]"),
        ("only-listed-members", "\"interests\": [\"rugby\", \"tennis\"]"),
        ("single-listed-member", "\"interests\": [\"rugby\"]"),
        ("member-at-bound", "\"scores\": [40, 90]"),
        ("members-below-bound", "\"scores\": [40, 89.99]"),
        ("string-member-not-numeric", "\"scores\": [\"95\"]"),
    ];

    private static readonly Dictionary<string, HashSet<string>> Expected = new()
    {
        ["anything-but"] = ["one-unlisted-member"],
        ["numeric"] = ["member-at-bound"],
    };

    /// <summary>
    /// With FilterPolicyScope MessageBody, a body array meets each operator member by member:
    /// <c>anything-but [rugby, tennis]</c> passes only an array with an unlisted member, and <c>&gt;= 90</c>
    /// passes [40, 90] but withholds [40, 89.99] and a string "95".
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.message-body-array-property-meets-anything-but-and-numeric-member-by-member")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var topicArn = await CreateTopic(ctx, "sim2real-xsvc-barr-", Check);

        var urls = new Dictionary<string, string>();
        foreach (var (role, policy) in Policies)
        {
            var (url, arn) = await CreateQueue(ctx, $"sim2real-xsvc-barr-{role[..3]}-", Check, topicArn);
            await Subscribe(ctx, topicArn, arn, new()
            {
                ["RawMessageDelivery"] = "true", ["FilterPolicy"] = policy, ["FilterPolicyScope"] = "MessageBody",
            });
            urls[role] = url;
        }

        var (controlUrl, controlArn) = await CreateQueue(ctx, "sim2real-xsvc-barr-ctl-", Check, topicArn);
        await Subscribe(ctx, topicArn, controlArn, new() { ["RawMessageDelivery"] = "true" });

        foreach (var (label, props) in Cases)
        {
            await sns.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = $"{{\"case\": \"{label}\", {props}}}" });
        }

        var all = Cases.Select(c => c.Label).ToHashSet();
        var (latency, controlSeen) = await CollectLabels(ctx, controlUrl, all, CaseOf);
        Ensure(SortedSet(controlSeen).SequenceEqual(SortedSet(all)),
            $"the unfiltered subscription received {Py.Repr(SortedSet(controlSeen))}, expected every case");

        foreach (var (role, want) in Expected)
        {
            var (_, seen) = await CollectLabels(ctx, urls[role], want, CaseOf);
            seen.AddRange(await AbsentFor(ctx, urls[role], latency, CaseOf));
            var policy = Policies.Single(p => p.Role == role).Policy;
            Ensure(SortedSet(seen).SequenceEqual(SortedSet(want)),
                $"{role} body policy {ReprJson(JsonNode.Parse(policy))} received {Py.Repr(SortedSet(seen))}, " +
                $"expected {Py.Repr(SortedSet(want))}");
        }
    }

    /// <summary>The case label of a received body.</summary>
    private static string CaseOf(Message message) => (string)JsonNode.Parse(message.Body)!["case"]!;
}
