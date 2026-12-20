// Translated from behavioral/sns/check_tag_resource_on_a_subscription_arn_rejected_while_its_topic_takes_the_same_tag.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.SimpleNotificationService;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.tag-resource-on-a-subscription-arn-rejected-while-its-topic-takes-the-same-tag</summary>
[Category("AwsEvaluationSuite")]
public sealed class TagResourceOnASubscriptionArnRejectedWhileItsTopicTakesTheSameTag
{
    private const string NotTaggable = "Invalid parameter: The given ARN is not supported by tagging operations";

    /// <summary>
    /// Tagging addresses topics only: TagResource on a subscription ARN is refused InvalidParameter
    /// and stores nothing, while the identical tag on that subscription's topic is accepted.
    /// </summary>
    [Test]
    [DisplayName("sns.tag-resource-on-a-subscription-arn-rejected-while-its-topic-takes-the-same-tag")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var topicName = FidelityContext.UniqueName("sim2real-tagsub-");
        var topicArn = (await sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = topicName, Tags = [new() { Key = "sim2real", Value = topicName }],
        })).TopicArn;
        ctx.OnCleanup(Teardown(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = topicArn }), "NotFound"));

        // An sqs endpoint is confirmed at once; nothing is published, so no delivery is attempted.
        var queueArn = $"arn:aws:sqs:{ctx.Region}:{ctx.Account}:{FidelityContext.UniqueName("sim2real-tagsub-q-")}";
        var subArn = (await sns.SubscribeAsync(new SubscribeRequest
        {
            TopicArn = topicArn, Protocol = "sqs", Endpoint = queueArn, ReturnSubscriptionArn = true,
        })).SubscriptionArn;
        ctx.OnCleanup(Teardown(() => sns.UnsubscribeAsync(new UnsubscribeRequest { SubscriptionArn = subArn }), "NotFound"));
        Ensure(subArn.StartsWith(topicArn + ":", StringComparison.Ordinal),
            $"the subscription ARN should extend its topic ARN, got shape {subArn.Count(c => c == ':')} colons");

        var wanted = new Tag { Key = "team", Value = "ledger" };

        // Positive control: the topic accepts the tag and lists it beside its create-time tag.
        await sns.TagResourceAsync(new TagResourceRequest { ResourceArn = topicArn, Tags = [wanted] });
        var topicTags = await TagMap(sns, topicArn);
        Ensure(SameTags(topicTags, new() { ["sim2real"] = topicName, ["team"] = "ledger" }),
            $"topic tags after TagResource were {Py.Repr(topicTags)}");

        // The refused call: the same tag aimed at the subscription.
        var got = await Refusal(() => sns.TagResourceAsync(new TagResourceRequest
        {
            ResourceArn = subArn, Tags = [new() { Key = "owner", Value = "billing" }],
        }));
        Ensure(got == ("InvalidParameter", NotTaggable), $"TagResource on a subscription ARN answered {Py.Repr(got)}");

        // Nothing was stored: the subscription has no tag view, and the topic did not absorb the tag.
        got = await Refusal(() => sns.ListTagsForResourceAsync(new ListTagsForResourceRequest { ResourceArn = subArn }));
        Ensure(got == ("InvalidParameter", NotTaggable), $"ListTagsForResource on a subscription ARN answered {Py.Repr(got)}");
        got = await Refusal(() => sns.UntagResourceAsync(new UntagResourceRequest { ResourceArn = subArn, TagKeys = ["owner"] }));
        Ensure(got == ("InvalidParameter", NotTaggable), $"UntagResource on a subscription ARN answered {Py.Repr(got)}");
        topicTags = await TagMap(sns, topicArn);
        Ensure(SameTags(topicTags, new() { ["sim2real"] = topicName, ["team"] = "ledger" }),
            $"the refused subscription tag changed the topic's tags to {Py.Repr(topicTags)}");

        // The subscription itself is untouched by the refusals.
        var attrs = (await sns.GetSubscriptionAttributesAsync(new GetSubscriptionAttributesRequest { SubscriptionArn = subArn })).Attributes ?? [];
        var seen = (attrs.GetValueOrDefault("TopicArn") == topicArn, attrs.GetValueOrDefault("Protocol"), attrs.GetValueOrDefault("Endpoint") == queueArn);
        Ensure(seen == (true, "sqs", true), $"subscription after the refusals read {Py.Repr(seen)}");

        // The topic still takes a further tag after the refusals.
        await sns.TagResourceAsync(new TagResourceRequest { ResourceArn = topicArn, Tags = [new() { Key = "owner", Value = "billing" }] });
        topicTags = await TagMap(sns, topicArn);
        Ensure(SameTags(topicTags, new() { ["sim2real"] = topicName, ["team"] = "ledger", ["owner"] = "billing" }),
            $"topic tags after the follow-up TagResource were {Py.Repr(topicTags)}");
    }

    private static async Task<Dictionary<string, string>> TagMap(AmazonSimpleNotificationServiceClient sns, string arn) =>
        ((await sns.ListTagsForResourceAsync(new ListTagsForResourceRequest { ResourceArn = arn })).Tags ?? [])
        .ToDictionary(t => t.Key, t => t.Value, StringComparer.Ordinal);

    /// <summary>Python's dict <c>==</c>.</summary>
    private static bool SameTags(Dictionary<string, string> got, Dictionary<string, string> expected) =>
        got.Count == expected.Count && expected.All(e => got.TryGetValue(e.Key, out var v) && v == e.Value);
}
