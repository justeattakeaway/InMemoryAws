// Translated from behavioral/sns__sqs/check_sqs_subscriber_count_is_region_scoped_a_cross_region_subscription_lists_only_in_the_topics_region.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.sqs-subscriber-count-is-region-scoped-a-cross-region-subscription-lists-only-in-the-topics-region</summary>
[Category("AwsEvaluationSuite")]
public sealed class SqsSubscriberCountIsRegionScopedACrossRegionSubscriptionListsOnlyInTheTopicsRegion
{
    private const string Check = "sqs-subscriber-count-is-region-scoped-a-cross-region-subscription-lists-only-in-the-topics-region";

    /// <summary>
    /// A subscription lives in its TOPIC's region: ListSubscriptions there lists it, and the
    /// queue's own region does not -- the region partition a region-qualified subscriber count
    /// depends on.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.sqs-subscriber-count-is-region-scoped-a-cross-region-subscription-lists-only-in-the-topics-region")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        // Region literals: not a pinned resource region -- just "some OTHER commercial region than
        // ctx.region", needed because the claim is the partition between two regions.
        var other = ctx.Region != "us-east-1" ? "us-east-1" : "us-west-2";
        var hereTopic = await MakeTopic(ctx, tag: Check);
        var thereTopic = await MakeTopic(ctx, region: other, tag: Check);
        var q = await MakeQueue(ctx, tag: Check); // in ctx.region; subscribed from BOTH regions
        var hereSub = await MakeSubscription(ctx, hereTopic, "sqs", q.Arn);
        var thereSub = await MakeSubscription(ctx, thereTopic, "sqs", q.Arn, region: other);
        Ensure(thereSub.StartsWith($"arn:aws:sns:{other}:", StringComparison.Ordinal),
            $"a subscription on a {other} topic should carry the topic's region, got {Py.Repr(thereSub)}");
        string[] mine = [hereTopic, thereTopic];
        var here = await Poll(() => SubscriptionsOf(ctx, mine), s => s.Count >= 1,
            description: $"{ctx.Region} lists its subscription", repr: s => Py.Repr(s.Select(Row).ToList()));
        var there = await Poll(() => SubscriptionsOf(ctx, mine, region: other), s => s.Count >= 1,
            description: $"{other} lists its subscription", repr: s => Py.Repr(s.Select(Row).ToList()));
        Ensure(here.Select(s => s.SubscriptionArn).SequenceEqual([hereSub]),
            $"{ctx.Region} lists {Py.Repr(here.Select(s => s.SubscriptionArn).ToList())}, expected only its own " +
            $"{Py.Repr(hereSub)} -- the {other} topic's subscription must not leak into this region");
        Ensure(there.Select(s => s.SubscriptionArn).SequenceEqual([thereSub]),
            $"{other} lists {Py.Repr(there.Select(s => s.SubscriptionArn).ToList())}, expected only {Py.Repr(thereSub)}");
        Ensure(there[0].Endpoint == q.Arn,
            $"the cross-region subscription's endpoint is {Py.Repr(there[0].Endpoint)}, expected the {ctx.Region} queue {Py.Repr(q.Arn)}");
        Ensure(SqsCount(here) == 1 && SqsCount(there) == 1,
            $"each region should count exactly one SQS subscriber on our topics, got {SqsCount(here)} here and {SqsCount(there)} in {other}");
    }
}
