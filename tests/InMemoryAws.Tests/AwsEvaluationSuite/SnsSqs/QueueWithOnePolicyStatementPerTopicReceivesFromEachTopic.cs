// Translated from behavioral/sns__sqs/check_queue_with_one_policy_statement_per_topic_receives_from_each_topic.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.queue-with-one-policy-statement-per-topic-receives-from-each-topic</summary>
[Category("AwsEvaluationSuite")]
public sealed class QueueWithOnePolicyStatementPerTopicReceivesFromEachTopic
{
    private const string Check = "queue-with-one-policy-statement-per-topic-receives-from-each-topic";
    private const int ReceiveWaitS = 90;

    /// <summary>
    /// A queue subscribed to two topics, whose policy holds one statement per topic scoped by
    /// aws:SourceArn, receives each topic's notification stamped with that topic's ARN.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.queue-with-one-policy-statement-per-topic-receives-from-each-topic")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var sqs = ctx.Sqs;

        var (url, queueArn) = await CreateQueue(ctx, "sim2real-xsvc-fanin-", Check);

        var topics = new List<(string Label, string Arn)>();
        foreach (var label in new[] { "orders", "refunds" })
        {
            topics.Add((label, await CreateTopic(ctx, $"sim2real-xsvc-{label}-", Check)));
        }

        var policy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(topics.Select(t => (JsonNode?)Statement($"From{char.ToUpperInvariant(t.Label[0])}{t.Label[1..]}", queueArn, t.Arn)).ToArray()),
        };
        await sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest { QueueUrl = url, Attributes = new() { ["Policy"] = policy.ToJsonString() } });
        var stored = JsonNode.Parse((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["Policy"] }))
            .Attributes["Policy"])!;
        var storedSources = stored["Statement"]!.AsArray().Select(s => (string)s!["Condition"]!["ArnEquals"]!["aws:SourceArn"]!).Order(StringComparer.Ordinal).ToList();
        var topicArns = topics.Select(t => t.Arn).ToList();
        Ensure(storedSources.SequenceEqual(topicArns.Order(StringComparer.Ordinal)),
            $"the stored policy holds {storedSources.Count} SourceArn-scoped statement(s), " +
            $"{storedSources.ToHashSet().Intersect(topicArns).Count()} of them naming one of the two topics");

        foreach (var (_, arn) in topics)
        {
            await Subscribe(ctx, arn, queueArn);
        }

        var published = new Dictionary<string, (string, string)>();
        foreach (var (label, arn) in topics)
        {
            var body = $"{label}-{FidelityContext.UniqueName("m-")}";
            published[(await sns.PublishAsync(new PublishRequest { TopicArn = arn, Message = body })).MessageId] = (arn, body);
        }

        var envelopes = await DrainEnvelopes(ctx, url, published.Count);
        var got = envelopes.ToDictionary(e => Get(e, "MessageId")!, e => (Get(e, "TopicArn")!, Get(e, "Message")!));
        Ensure(got.Count == published.Count && got.All(kv => published.TryGetValue(kv.Key, out var v) && v == kv.Value),
            $"the queue received {Py.Repr(got.Values.Select(v => v.Item2).Order(StringComparer.Ordinal).ToList())} with topic match " +
            $"{Py.Repr(published.Select(kv => got.TryGetValue(kv.Key, out var g) && g == kv.Value).ToList())}; expected one per topic");
        Ensure(envelopes.All(e => Get(e, "Type") == "Notification"), $"envelope types were {Py.Repr(envelopes.Select(e => Get(e, "Type")).ToList())}");
    }

    private static JsonObject Statement(string sid, string queueArn, string topicArn) => new()
    {
        ["Sid"] = sid,
        ["Effect"] = "Allow",
        ["Principal"] = new JsonObject { ["Service"] = "sns.amazonaws.com" },
        ["Action"] = "sqs:SendMessage",
        ["Resource"] = queueArn,
        ["Condition"] = new JsonObject { ["ArnEquals"] = new JsonObject { ["aws:SourceArn"] = topicArn } },
    };

    /// <summary>Notification envelopes from the queue until <paramref name="want"/> distinct ones arrived.</summary>
    private static async Task<List<JsonObject>> DrainEnvelopes(FidelityContext ctx, string url, int want)
    {
        var got = new Dictionary<string, JsonObject>();
        var deadline = FidelityTime.StartNew();
        while (got.Count < want)
        {
            Ensure(deadline.Elapsed < TimeSpan.FromSeconds(ReceiveWaitS),
                $"only {got.Count} of {want} notifications arrived in {ReceiveWaitS}s: " +
                $"{Py.Repr(got.Values.Select(e => Get(e, "Message")).Order(StringComparer.Ordinal).ToList())}");
            foreach (var m in await ReceiveAndDelete(ctx, url, waitSeconds: 5))
            {
                var env = JsonNode.Parse(m.Body)!.AsObject();
                got[Get(env, "MessageId")!] = env;
            }
        }

        return got.Values.ToList();
    }
}
