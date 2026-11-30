// Translated from behavioral/sns__sqs/check_sqs_subscriber_count_aggregates_across_topics_and_excludes_other_protocols.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.sqs-subscriber-count-aggregates-across-topics-and-excludes-other-protocols</summary>
[Category("AwsEvaluationSuite")]
public sealed class SqsSubscriberCountAggregatesAcrossTopicsAndExcludesOtherProtocols
{
    private const string Check = "sqs-subscriber-count-aggregates-across-topics-and-excludes-other-protocols";

    /// <summary>
    /// The account-wide subscription listing aggregates SQS subscribers across two topics into one
    /// total, with a per-topic breakdown, and excludes a non-SQS subscriber on one of those topics.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.sqs-subscriber-count-aggregates-across-topics-and-excludes-other-protocols")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var topicA = await MakeTopic(ctx, tag: Check);
        var topicB = await MakeTopic(ctx, tag: Check);
        var queues = new List<(string Url, string Arn)>();
        for (var i = 0; i < 3; i++)
        {
            queues.Add(await MakeQueue(ctx, tag: Check));
        }

        var subs = new Dictionary<string, (string, string)>
        {
            [await MakeSubscription(ctx, topicA, "sqs", queues[0].Arn)] = (topicA, "sqs"),
            [await MakeSubscription(ctx, topicA, "sqs", queues[1].Arn)] = (topicA, "sqs"),
            [await MakeSubscription(ctx, topicB, "sqs", queues[2].Arn)] = (topicB, "sqs"),
        };
        // A non-SQS subscriber on the same topic: a Lambda endpoint is confirmed immediately (no
        // handshake), so it is listed exactly like an SQS one and only the Protocol filter excludes it.
        var fn = $"arn:aws:lambda:{ctx.Region}:{ctx.Account}:function:{FidelityContext.UniqueName("sim2real-scn-nofn-")}";
        subs[await MakeSubscription(ctx, topicA, "lambda", fn)] = (topicA, "lambda");
        Ensure(subs.All(kv => kv.Key.StartsWith($"{kv.Value.Item1}:", StringComparison.Ordinal)),
            $"every SubscriptionArn should extend its topic ARN, got {Py.Repr(subs.Keys.Order(StringComparer.Ordinal).ToList())}");

        var listed = await Poll(() => SubscriptionsOf(ctx, [topicA, topicB]), s => s.Count == subs.Count,
            description: $"ListSubscriptions shows {subs.Count} subscriptions on our topics", repr: s => Py.Repr(s.Select(Row).ToList()));
        var got = listed.ToDictionary(s => s.SubscriptionArn, s => (s.TopicArn, s.Protocol));
        Ensure(got.Count == subs.Count && got.All(kv => subs.TryGetValue(kv.Key, out var v) && v == kv.Value),
            $"ListSubscriptions reports {Py.Repr(got)}, expected {Py.Repr(subs)}");

        var count = SqsCount(listed);
        Ensure(count == 3,
            $"the protocol-filtered aggregate is {count}, expected 3 SQS subscribers across two " +
            $"topics; listing was {Py.Repr(listed.Select(s => (s.TopicArn[^12..], s.Protocol)).ToList())}");
        var perTopic = new[] { topicA, topicB }.ToDictionary(t => t, t => listed.Count(s => s.TopicArn == t && s.Protocol == "sqs"));
        Ensure(perTopic[topicA] == 2 && perTopic[topicB] == 1,
            $"per-topic SQS subscriber counts are {Py.Repr(perTopic)}, expected 2 on the first topic and 1 on the second");
        var endpoints = listed.Where(s => s.Protocol == "sqs").Select(s => s.Endpoint).Order(StringComparer.Ordinal).ToList();
        var want = queues.Select(q => q.Arn).Order(StringComparer.Ordinal).ToList();
        Ensure(endpoints.SequenceEqual(want), $"the SQS subscribers' endpoints are {Py.Repr(endpoints)}, expected the three queue ARNs {Py.Repr(want)}");
    }
}
