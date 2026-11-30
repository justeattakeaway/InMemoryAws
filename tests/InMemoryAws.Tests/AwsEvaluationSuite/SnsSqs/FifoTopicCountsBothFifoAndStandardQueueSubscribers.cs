// Translated from behavioral/sns__sqs/check_fifo_topic_counts_both_fifo_and_standard_queue_subscribers.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.fifo-topic-counts-both-fifo-and-standard-queue-subscribers</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoTopicCountsBothFifoAndStandardQueueSubscribers
{
    private const string Check = "fifo-topic-counts-both-fifo-and-standard-queue-subscribers";

    /// <summary>
    /// A FIFO topic accepts a FIFO queue AND a standard queue; both are listed and counted as SQS
    /// subscribers. A FIFO topic fanning out to a standard queue was not always allowed, and each
    /// subscription is an ordinary <c>sqs</c> entry for the count regardless of the queue's own type.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.fifo-topic-counts-both-fifo-and-standard-queue-subscribers")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var topic = await MakeTopic(ctx, fifo: true, tag: Check);
        var fq = await MakeQueue(ctx, fifo: true, tag: Check);
        var sq = await MakeQueue(ctx, tag: Check);
        var subs = new[] { await MakeSubscription(ctx, topic, "sqs", fq.Arn), await MakeSubscription(ctx, topic, "sqs", sq.Arn) }
            .Order(StringComparer.Ordinal).ToList();
        Ensure(subs.All(s => s.StartsWith($"{topic}:", StringComparison.Ordinal)), $"unexpected SubscriptionArns {Py.Repr(subs)}");
        var listed = await Poll(() => SubscriptionsOf(ctx, [topic]), s => s.Count >= 2,
            description: "ListSubscriptions shows both FIFO-topic subscriptions", repr: s => Py.Repr(s.Select(Row).ToList()));
        var got = listed.Select(s => (s.SubscriptionArn, s.Endpoint)).OrderBy(p => p.SubscriptionArn, StringComparer.Ordinal).ThenBy(p => p.Endpoint, StringComparer.Ordinal).ToList();
        var want = new List<(string, string)>();
        foreach (var s in subs)
        {
            want.Add((s, (await ctx.Sns.GetSubscriptionAttributesAsync(new GetSubscriptionAttributesRequest { SubscriptionArn = s })).Attributes["Endpoint"]));
        }

        want = want.OrderBy(p => p.Item1, StringComparer.Ordinal).ThenBy(p => p.Item2, StringComparer.Ordinal).ToList();
        Ensure(got.SequenceEqual(want), $"ListSubscriptions shows {Py.Repr(got)}, expected {Py.Repr(want)}");
        Ensure(got.Select(p => p.Endpoint).Order(StringComparer.Ordinal).SequenceEqual(new[] { fq.Arn, sq.Arn }.Order(StringComparer.Ordinal)),
            $"the subscribers' endpoints are {Py.Repr(got.Select(p => p.Endpoint).ToList())}, expected the FIFO and the " +
            "standard queue");
        Ensure(SqsCount(listed) == 2, $"the SQS count is {SqsCount(listed)}, expected 2");
    }
}
