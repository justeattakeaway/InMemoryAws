// Translated from behavioral/sns__sqs/check_protocol_string_is_case_insensitive_and_resolves_to_the_existing_subscription.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.protocol-string-is-case-insensitive-and-resolves-to-the-existing-subscription</summary>
[Category("AwsEvaluationSuite")]
public sealed class ProtocolStringIsCaseInsensitiveAndResolvesToTheExistingSubscription
{
    private const string Check = "protocol-string-is-case-insensitive-and-resolves-to-the-existing-subscription";

    /// <summary>
    /// Subscribe normalises the protocol string: <c>Protocol="SQS"</c> resolves to the existing
    /// lower-case <c>sqs</c> subscription rather than minting a second one, and every listing and read
    /// still reports <c>sqs</c>.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.protocol-string-is-case-insensitive-and-resolves-to-the-existing-subscription")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var topic = await MakeTopic(ctx, tag: Check);
        var q = await MakeQueue(ctx, tag: Check);
        var lower = await MakeSubscription(ctx, topic, "sqs", q.Arn);
        var upper = (await ctx.Sns.SubscribeAsync(new SubscribeRequest { TopicArn = topic, Protocol = "SQS", Endpoint = q.Arn })).SubscriptionArn;
        Ensure(upper == lower, $"Protocol='SQS' returned {Py.Repr(upper)}, expected the existing subscription {Py.Repr(lower)}");
        var listed = await Poll(() => ByTopic(ctx, topic), s => s.Count >= 1,
            description: "the topic lists its subscription", repr: s => Py.Repr(s.Select(Row).ToList()));
        var protocols = listed.Select(s => (s.SubscriptionArn, s.Protocol)).ToList();
        Ensure(protocols.SequenceEqual([(lower, "sqs")]), $"the topic lists {Py.Repr(protocols)}, expected one subscription with Protocol 'sqs'");
        var attrs = (await ctx.Sns.GetSubscriptionAttributesAsync(new GetSubscriptionAttributesRequest { SubscriptionArn = lower })).Attributes;
        Ensure(attrs["Protocol"] == "sqs", $"GetSubscriptionAttributes reports {Py.Repr(attrs["Protocol"])}");
    }
}
