// Translated from behavioral/sns__sqs/check_list_subscriptions_by_topic_with_another_regions_topic_arn_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.list-subscriptions-by-topic-with-another-regions-topic-arn-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListSubscriptionsByTopicWithAnotherRegionsTopicArnRejected
{
    /// <summary>
    /// ListSubscriptionsByTopic for another region's topic ARN is rejected with InvalidParameter
    /// "Invalid parameter: TopicArn", while the same call in the topic's own region lists its
    /// subscriber.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.list-subscriptions-by-topic-with-another-regions-topic-arn-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        // Any commercial region other than ctx.region; the claim is the partition between two regions.
        var other = ctx.Region != "us-east-1" ? "us-east-1" : "us-west-2";
        var there = await MakeTopic(ctx, region: other);
        var q = await MakeQueue(ctx);
        var sub = await MakeSubscription(ctx, there, "sqs", q.Arn, region: other);
        var (code, codeMsg) = await Refusal(() => ctx.Sns.ListSubscriptionsByTopicAsync(new ListSubscriptionsByTopicRequest { TopicArn = there }));
        Ensure(code == "InvalidParameter", $"{ctx.Region} listing a {other} topic's subscriptions raised {Py.Repr(code)}");
        const string want = "Invalid parameter: TopicArn";
        Ensure(codeMsg == want, $"{ctx.Region} listing a {other} topic's subscriptions said {Py.Repr(codeMsg)}, expected {Py.Repr(want)}");
        var listed = await Poll(() => ByTopic(ctx, there, region: other), s => s.Count >= 1,
            description: $"{other} lists the topic's subscriber", repr: s => Py.Repr(s.Select(Row).ToList()));
        Ensure(listed.Select(s => s.SubscriptionArn).SequenceEqual([sub]),
            $"the topic's own region lists {Py.Repr(listed.Select(s => s.SubscriptionArn).ToList())}, expected [{Py.Repr(sub)}]");
    }
}
