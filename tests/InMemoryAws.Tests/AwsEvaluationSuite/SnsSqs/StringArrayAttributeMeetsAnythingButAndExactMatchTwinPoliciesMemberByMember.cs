// Translated from behavioral/sns__sqs/check_string_array_attribute_meets_anything_but_and_exact_match_twin_policies_member_by_member.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using SnsMessageAttributeValue = Amazon.SimpleNotificationService.Model.MessageAttributeValue;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.string-array-attribute-meets-anything-but-and-exact-match-twin-policies-member-by-member</summary>
[Category("AwsEvaluationSuite")]
public sealed class StringArrayAttributeMeetsAnythingButAndExactMatchTwinPoliciesMemberByMember
{
    private const string Tag = "string-array-anything-but";

    // label -> (DataType, StringValue) of the `interests` attribute it is published with (json.dumps's separators).
    private static readonly (string Label, string DataType, string Value)[] Publishes =
    [
        ("mixed", "String.Array", "[\"rugby\", \"baseball\"]"),
        ("listed-only", "String.Array", "[\"tennis\", \"rugby\"]"),
        ("unlisted-only", "String.Array", "[\"golf\", \"baseball\"]"),
        ("single-listed", "String.Array", "[\"rugby\"]"),
        ("plain-string", "String", "golf"),
    ];

    private static JsonObject Excluding() =>
        new() { ["interests"] = new JsonArray(new JsonObject { ["anything-but"] = new JsonArray("rugby", "tennis") }) };

    private static JsonObject Including() => new() { ["interests"] = new JsonArray("rugby", "tennis") };

    /// <summary>
    /// A String.Array attribute is matched member by member: <c>[rugby, tennis]</c> takes any array
    /// naming either, <c>anything-but [rugby, tennis]</c> takes an array with an unlisted member, and an
    /// array holding only listed members reaches the exact-match twin alone.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.string-array-attribute-meets-anything-but-and-exact-match-twin-policies-member-by-member")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;

        var topicArn = await CreateTopic(ctx, "sim2real-xsvc-strarr-", Tag);
        var (exclUrl, exclArn) = await CreateQueue(ctx, "sim2real-xsvc-strarr-excl-", Tag, topicArn);
        var (inclUrl, inclArn) = await CreateQueue(ctx, "sim2real-xsvc-strarr-incl-", Tag, topicArn);

        foreach (var (queueArn, policy) in new[] { (exclArn, Excluding()), (inclArn, Including()) })
        {
            await Subscribe(ctx, topicArn, queueArn, new() { ["RawMessageDelivery"] = "true", ["FilterPolicy"] = policy.ToJsonString() });
        }

        foreach (var (label, dataType, value) in Publishes)
        {
            await sns.PublishAsync(new PublishRequest
            {
                TopicArn = topicArn, Message = label,
                MessageAttributes = new() { ["interests"] = new SnsMessageAttributeValue { DataType = dataType, StringValue = value } },
            });
        }

        HashSet<string> wantExcl = ["mixed", "unlisted-only", "plain-string"];
        HashSet<string> wantIncl = ["mixed", "listed-only", "single-listed"];
        var seen = await Gather(ctx, new() { [exclUrl] = wantExcl, [inclUrl] = wantIncl });
        await AssertDrained(ctx, exclUrl, "anything-but [rugby, tennis]");
        await AssertDrained(ctx, inclUrl, "exact-match [rugby, tennis]");

        Ensure(seen[inclUrl].ToHashSet().SetEquals(wantIncl),
            $"exact-match [rugby, tennis] subscription received {Py.Repr(SortedSet(seen[inclUrl]))}, expected exactly {Py.Repr(SortedSet(wantIncl))}");
        Ensure(seen[exclUrl].ToHashSet().SetEquals(wantExcl),
            $"anything-but [rugby, tennis] subscription received {Py.Repr(SortedSet(seen[exclUrl]))}, expected exactly {Py.Repr(SortedSet(wantExcl))}");
    }
}
