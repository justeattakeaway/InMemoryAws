// Translated from behavioral/sns__sqs/check_fifo_topic_false_creates_a_standard_topic_that_delivers_ungrouped_publishes.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SQS.Model;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsShapedResources;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.fifo-topic-false-creates-a-standard-topic-that-delivers-ungrouped-publishes</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoTopicFalseCreatesAStandardTopicThatDeliversUngroupedPublishes
{
    private const string Label = "sns-fifotopic-false";

    /// <summary>
    /// CreateTopic with FifoTopic set to "false" makes a standard topic: publishes without a group
    /// reach its queue, while a deduplication id and a FIFO queue subscriber are both refused.
    /// Reference: https://docs.aws.amazon.com/sns/latest/api/API_CreateTopic.html
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.fifo-topic-false-creates-a-standard-topic-that-delivers-ungrouped-publishes")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var name = FidelityContext.UniqueName("sim2real-sns-fifofalse-");
        var topicArn = await TopicNamed(ctx, name, Label, new() { ["FifoTopic"] = "false" });
        EnsureFullMatch(ArnPattern(ctx, "sns", name, "arn:aws[a-z-]*"), topicArn,
            $"TopicArn {Py.Repr(topicArn)} does not name the topic {Py.Repr(name)}");

        var attrs = await TopicAttributes(ctx, topicArn);
        Ensure(attrs.GetValueOrDefault("FifoTopic") is null,
            $"a standard topic reported FifoTopic={Py.Repr(attrs.GetValueOrDefault("FifoTopic"))}; expected the attribute absent");
        Ensure(!attrs.ContainsKey("ContentBasedDeduplication"),
            $"a standard topic reported ContentBasedDeduplication={Py.Repr(attrs.GetValueOrDefault("ContentBasedDeduplication"))}");

        var (qUrl, qArn) = await OwnQueue(ctx, FidelityContext.UniqueName("sim2real-sns-fifofalse-q-"), []);
        await AllowTopic(ctx, qUrl, qArn, topicArn);
        var subArn = await Subscribe(ctx, topicArn, qArn, new() { ["RawMessageDelivery"] = "true" });
        Ensure(subArn.StartsWith(topicArn + ":", StringComparison.Ordinal), $"subscription ARN {Py.Repr(subArn)} is not under the topic");

        var bodies = Enumerable.Range(0, 3).Select(i => $"ungrouped-{i}-{name}").ToHashSet();
        foreach (var body in SortedSet(bodies))
        {
            var resp = await sns.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = body });
            Ensure(resp.SequenceNumber is null,
                $"a standard topic's Publish returned a SequenceNumber: {Py.Repr(resp.SequenceNumber)}");
        }

        const string accepted = "the call was expected to be refused but returned";
        var refusedBody = $"with-dedup-id-{name}";
        var got = await RefusedOr(accepted, () => sns.PublishAsync(new PublishRequest
        {
            TopicArn = topicArn, Message = refusedBody, MessageDeduplicationId = "dedup-one",
        }));
        Ensure(got == ("InvalidParameter",
            "Invalid parameter: MessageDeduplicationId Reason: The request includes " +
            "MessageDeduplicationId parameter that is not valid for this topic type"),
            $"Publish with a deduplication id to a standard topic answered {Py.Repr(got)}");

        var arrived = await Collect(ctx, qUrl, bodies);
        Ensure(bodies.IsSubsetOf(arrived), $"missing from the queue: {Py.Repr(SortedSet(bodies.Except(arrived)))}");
        Ensure(!arrived.Contains(refusedBody), "the refused publish was delivered to the queue");

        var (fqUrl, fqArn) = await OwnQueue(ctx, FidelityContext.UniqueName("sim2real-sns-fifofalse-fq-") + ".fifo", new() { ["FifoQueue"] = "true" });
        await AllowTopic(ctx, fqUrl, fqArn, topicArn);
        got = await RefusedOr(accepted, () => sns.SubscribeAsync(new SubscribeRequest { TopicArn = topicArn, Protocol = "sqs", Endpoint = fqArn }));
        Ensure(got == ("InvalidParameter",
            "Invalid parameter: Invalid parameter: Endpoint Reason: FIFO SQS Queues can not " +
            "be subscribed to standard SNS topics"),
            $"subscribing a FIFO queue to the standard topic answered {Py.Repr(got)}");
    }

    /// <summary>A queue of the check's own; returns (url, arn).</summary>
    private static Task<(string Url, string Arn)> OwnQueue(FidelityContext ctx, string name, Dictionary<string, string> attributes) =>
        QueueNamed(ctx, name, Label, attributes, gone: ["AWS.SimpleQueueService.NonExistentQueue"],
            urlMessage: u => $"QueueUrl {Py.Repr(u)} does not end in the account and the queue name {Py.Repr(name)}",
            arnMessage: a => $"QueueArn {Py.Repr(a)} does not name the queue {Py.Repr(name)}", partition: "arn:aws[a-z-]*");

    /// <summary>Receive and delete until every wanted body has arrived, or the bounded wait ends.</summary>
    private static async Task<HashSet<string>> Collect(FidelityContext ctx, string url, HashSet<string> wanted)
    {
        var budget = BoundedWait(ctx, floor: 5.0, cap: 90.0, reserve: 30.0);
        var started = FidelityTime.StartNew();
        var seen = new HashSet<string>();
        while (!wanted.IsSubsetOf(seen) && started.Elapsed.TotalSeconds < budget)
        {
            var resp = await ctx.Sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2, VisibilityTimeout = 60,
            });
            foreach (var m in resp.Messages ?? [])
            {
                seen.Add(m.Body);
                await ctx.Sqs.DeleteMessageAsync(url, m.ReceiptHandle);
            }
        }

        return seen;
    }
}
