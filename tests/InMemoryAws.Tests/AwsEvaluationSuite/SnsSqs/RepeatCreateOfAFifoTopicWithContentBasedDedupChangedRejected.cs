// Translated from behavioral/sns__sqs/check_repeat_create_of_a_fifo_topic_with_content_based_dedup_changed_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SQS.Model;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsShapedResources;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.repeat-create-of-a-fifo-topic-with-content-based-dedup-changed-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class RepeatCreateOfAFifoTopicWithContentBasedDedupChangedRejected
{
    private const string Tag = "fifo-repeat";

    private static readonly (string? Code, string? Message) Different = (
        "InvalidParameter",
        "Invalid parameter: Attributes Reason: Topic already exists with different attributes");

    private static readonly (string? Code, string? Message) NoDedup = (
        "InvalidParameter",
        "Invalid parameter: The topic should either have ContentBasedDeduplication enabled " +
        "or MessageDeduplicationId provided explicitly");

    /// <summary>
    /// A repeat CreateTopic of a FIFO topic that flips ContentBasedDeduplication is refused and the
    /// topic keeps requiring explicit ids; once SetTopicAttributes flips it, the same repeat succeeds.
    /// Reference: https://docs.aws.amazon.com/sns/latest/api/API_CreateTopic.html
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.repeat-create-of-a-fifo-topic-with-content-based-dedup-changed-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var name = FidelityContext.UniqueName("sim2real-sns-fiforepeat-") + ".fifo";
        Dictionary<string, string> off = new() { ["FifoTopic"] = "true", ["ContentBasedDeduplication"] = "false" };
        Dictionary<string, string> on = new() { ["FifoTopic"] = "true", ["ContentBasedDeduplication"] = "true" };
        var topicArn = await TopicNamed(ctx, name, Tag, off);
        EnsureFullMatch(ArnPattern(ctx, "sns", name, "arn:aws[a-z-]*"), topicArn,
            $"TopicArn {Py.Repr(topicArn)} does not name the topic {Py.Repr(name)}");

        var same = (await sns.CreateTopicAsync(new CreateTopicRequest { Name = name, Attributes = off })).TopicArn;
        ctx.OnCleanup(Teardown(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = same }), "NotFound"));
        Ensure(same == topicArn, $"an identical repeat CreateTopic returned {Py.Repr(same)}, not the topic");

        const string accepted = "the call was expected to be refused but returned";
        var got = await RefusedOr(accepted, () => sns.CreateTopicAsync(new CreateTopicRequest { Name = name, Attributes = on }));
        Ensure(got == Different, $"a repeat CreateTopic flipping ContentBasedDeduplication answered {Py.Repr(got)}");
        var kept = await TopicAttributes(ctx, topicArn);
        var (fifo, dedup) = (kept.GetValueOrDefault("FifoTopic"), kept.GetValueOrDefault("ContentBasedDeduplication"));
        Ensure((fifo, dedup) == ("true", "false"),
            $"after the refused repeat the topic reads FifoTopic={Py.Repr(fifo)}, ContentBasedDeduplication={Py.Repr(dedup)}");

        var qName = FidelityContext.UniqueName("sim2real-sns-fiforepeat-q-") + ".fifo";
        var (qUrl, qArn) = await QueueNamed(ctx, qName, Tag, new() { ["FifoQueue"] = "true" },
            gone: ["AWS.SimpleQueueService.NonExistentQueue"],
            urlMessage: u => $"QueueUrl {Py.Repr(u)} does not end in the account and the queue name {Py.Repr(qName)}",
            arnMessage: a => $"QueueArn {Py.Repr(a)} does not name the queue {Py.Repr(qName)}", partition: "arn:aws[a-z-]*");
        await AllowTopic(ctx, qUrl, qArn, topicArn);
        var subArn = await Subscribe(ctx, topicArn, qArn, new() { ["RawMessageDelivery"] = "true" });
        Ensure(subArn.StartsWith(topicArn + ":", StringComparison.Ordinal), $"subscription ARN {Py.Repr(subArn)} is not under the topic");

        var unkeyed = $"unkeyed-{name}";
        got = await RefusedOr(accepted, () => sns.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = unkeyed, MessageGroupId = "g" }));
        Ensure(got == NoDedup, $"Publish without a deduplication id answered {Py.Repr(got)}");
        var keyed = $"keyed-{name}";
        await sns.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = keyed, MessageGroupId = "g", MessageDeduplicationId = "k1" });

        await sns.SetTopicAttributesAsync(new SetTopicAttributesRequest
        {
            TopicArn = topicArn, AttributeName = "ContentBasedDeduplication", AttributeValue = "true",
        });
        var flipped = (await sns.CreateTopicAsync(new CreateTopicRequest { Name = name, Attributes = on })).TopicArn;
        Ensure(flipped == topicArn,
            $"the repeat CreateTopic matching the updated attributes returned {Py.Repr(flipped)}, not the topic");
        var content = $"content-keyed-{name}";
        await sns.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = content, MessageGroupId = "g" });

        HashSet<string> wanted = [keyed, content];
        var arrived = await Collect(ctx, qUrl, wanted);
        Ensure(wanted.IsSubsetOf(arrived), $"missing from the FIFO queue: {Py.Repr(SortedSet(wanted.Except(arrived)))}");
        Ensure(!arrived.Contains(unkeyed), "the refused publish without a deduplication id was delivered");
    }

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
