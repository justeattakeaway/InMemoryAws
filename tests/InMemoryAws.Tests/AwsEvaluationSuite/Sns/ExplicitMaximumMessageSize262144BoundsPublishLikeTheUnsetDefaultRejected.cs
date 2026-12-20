// Translated from behavioral/sns/check_explicit_maximum_message_size_262144_bounds_publish_like_the_unset_default_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.SimpleNotificationService;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.explicit-maximum-message-size-262144-bounds-publish-like-the-unset-default-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ExplicitMaximumMessageSize262144BoundsPublishLikeTheUnsetDefaultRejected
{
    private const string Check = "explicit-maximum-message-size-262144-bounds-publish-like-the-unset-default-rejected";

    private const int DefaultLimit = 262144;

    private const int Lowered = 2048;

    /// <summary>
    /// A topic reporting no MaximumMessageSize bounds Publish at 262144 bytes, and a topic set to
    /// 262144 explicitly (after a lower value) reports it and draws the same boundary and refusal.
    /// </summary>
    [Test]
    [DisplayName("sns.explicit-maximum-message-size-262144-bounds-publish-like-the-unset-default-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var unset = await Topic(ctx, sns, "sim2real-sns-maxdef-unset-");
        var @explicit = await Topic(ctx, sns, "sim2real-sns-maxdef-set-");

        var @base = await Attributes(sns, unset);
        Ensure(!@base.ContainsKey("MaximumMessageSize"),
            $"a topic never given MaximumMessageSize must not report one, got " +
            $"{Py.Repr(@base.GetValueOrDefault("MaximumMessageSize"))}");
        await Boundary(sns, unset, DefaultLimit, "unset topic");

        await sns.SetTopicAttributesAsync(new SetTopicAttributesRequest
        {
            TopicArn = @explicit, AttributeName = "MaximumMessageSize", AttributeValue = Lowered.ToString(System.Globalization.CultureInfo.InvariantCulture),
        });
        await Boundary(sns, @explicit, Lowered, "topic lowered to 2048");

        await sns.SetTopicAttributesAsync(new SetTopicAttributesRequest
        {
            TopicArn = @explicit, AttributeName = "MaximumMessageSize", AttributeValue = DefaultLimit.ToString(System.Globalization.CultureInfo.InvariantCulture),
        });
        var after = await Attributes(sns, @explicit);
        Ensure(after.GetValueOrDefault("MaximumMessageSize") == "262144",
            $"a topic set to {DefaultLimit} must report it, got {Py.Repr(after.GetValueOrDefault("MaximumMessageSize"))}");
        await Boundary(sns, @explicit, DefaultLimit, "topic set to 262144");

        var still = await Attributes(sns, unset);
        Ensure(!still.ContainsKey("MaximumMessageSize"),
            $"publishing must not materialise MaximumMessageSize on the unset topic, got " +
            $"{Py.Repr(still.GetValueOrDefault("MaximumMessageSize"))}");
    }

    private static async Task<string> Topic(FidelityContext ctx, AmazonSimpleNotificationServiceClient sns, string prefix)
    {
        var name = FidelityContext.UniqueName(prefix);
        var arn = (await sns.CreateTopicAsync(new CreateTopicRequest { Name = name, Tags = [new() { Key = "sim2real", Value = Check }] })).TopicArn;
        ctx.OnCleanup(Teardown(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = arn }), "NotFound"));
        return arn;
    }

    private static async Task<Dictionary<string, string>> Attributes(AmazonSimpleNotificationServiceClient sns, string arn) =>
        (await sns.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = arn })).Attributes ?? [];

    /// <summary>A body of exactly <paramref name="limit"/> bytes is accepted and one byte more is refused.</summary>
    private static async Task Boundary(AmazonSimpleNotificationServiceClient sns, string arn, int limit, string label)
    {
        var atLimit = await sns.PublishAsync(new PublishRequest { TopicArn = arn, Message = new string('m', limit) });
        Ensure(LowercaseUuid.IsMatch(atLimit.MessageId ?? ""),
            $"{label}: a {limit}-byte publish must be accepted with a UUID MessageId, got " +
            $"{Py.Repr(atLimit.MessageId)}");
        var got = await Refusal(() => sns.PublishAsync(new PublishRequest { TopicArn = arn, Message = new string('m', limit + 1) }));
        Ensure(got == ("InvalidParameter", "Invalid parameter: Message too long"),
            $"{label}: a {limit + 1}-byte publish must be refused InvalidParameter " +
            $"'Invalid parameter: Message too long', got {Py.Repr(got)}");
    }
}
