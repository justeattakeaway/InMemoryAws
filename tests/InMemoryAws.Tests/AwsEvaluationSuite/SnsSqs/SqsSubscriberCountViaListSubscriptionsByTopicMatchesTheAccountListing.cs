// Translated from behavioral/sns__sqs/check_sqs_subscriber_count_via_list_subscriptions_by_topic_matches_the_account_listing.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.sqs-subscriber-count-via-list-subscriptions-by-topic-matches-the-account-listing</summary>
[Category("AwsEvaluationSuite")]
public sealed class SqsSubscriberCountViaListSubscriptionsByTopicMatchesTheAccountListing
{
    private const string Check = "sqs-subscriber-count-via-list-subscriptions-by-topic-matches-the-account-listing";

    /// <summary>
    /// Summing ListSubscriptionsByTopic over every topic reaches the same SQS subscriber set --
    /// same SubscriptionArns, protocols and endpoints -- as the account-wide ListSubscriptions call,
    /// since both are views into the same subscription store.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.sqs-subscriber-count-via-list-subscriptions-by-topic-matches-the-account-listing")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var topics = new List<string>();
        for (var i = 0; i < 2; i++)
        {
            topics.Add(await MakeTopic(ctx, tag: Check));
        }

        var created = new List<string>();
        for (var i = 0; i < topics.Count; i++)
        {
            for (var j = 0; j < i + 1; j++) // 1 subscriber on the first topic, 2 on the second
            {
                var q = await MakeQueue(ctx, tag: Check);
                created.Add(await MakeSubscription(ctx, topics[i], "sqs", q.Arn));
            }
        }

        Ensure(created.Distinct().Count() == 3, $"expected 3 distinct SubscriptionArns, got {Py.Repr(created)}");

        async Task<List<(string, string, string)>> PerTopicRoute()
        {
            var rows = new List<(string, string, string)>();
            foreach (var t in topics)
            {
                rows.AddRange((await ByTopic(ctx, t)).Select(s => (s.SubscriptionArn, s.Protocol, s.Endpoint)));
            }

            return Sorted(rows);
        }

        async Task<List<(string, string, string)>> AccountRoute() =>
            Sorted((await SubscriptionsOf(ctx, topics)).Select(s => (s.SubscriptionArn, s.Protocol, s.Endpoint)));

        var byTopic = await Poll(PerTopicRoute, r => r.Count == 3, description: "ListSubscriptionsByTopic shows 3 subscriptions in total");
        var account = await Poll(AccountRoute, r => r.Count == 3, description: "ListSubscriptions shows 3 subscriptions on our topics");
        Ensure(byTopic.SequenceEqual(account), $"the per-topic route lists {Py.Repr(byTopic)} but the account-wide route lists {Py.Repr(account)}");
        Ensure(byTopic.Select(r => r.Item1).Order(StringComparer.Ordinal).SequenceEqual(created.Order(StringComparer.Ordinal)),
            $"the listings name {Py.Repr(byTopic.Select(r => r.Item1).ToList())}, Subscribe returned {Py.Repr(created.Order(StringComparer.Ordinal).ToList())}");
        var counts = new List<int>();
        foreach (var t in topics)
        {
            counts.Add(SqsCount(await ByTopic(ctx, t)));
        }

        Ensure(counts.SequenceEqual([1, 2]), $"per-topic SQS counts are {Py.Repr(counts)}, expected [1, 2]");
        var accountCount = SqsCount(await SubscriptionsOf(ctx, topics));
        Ensure(counts.Sum() == accountCount && accountCount == 3,
            $"the summed per-topic count {counts.Sum()} disagrees with the account-wide count " +
            $"{SqsCount(await SubscriptionsOf(ctx, topics))}; both should be 3");
    }

    private static List<(string, string, string)> Sorted(IEnumerable<(string, string, string)> rows) =>
        rows.OrderBy(r => r.Item1, StringComparer.Ordinal).ThenBy(r => r.Item2, StringComparer.Ordinal)
            .ThenBy(r => r.Item3, StringComparer.Ordinal).ToList();
}
