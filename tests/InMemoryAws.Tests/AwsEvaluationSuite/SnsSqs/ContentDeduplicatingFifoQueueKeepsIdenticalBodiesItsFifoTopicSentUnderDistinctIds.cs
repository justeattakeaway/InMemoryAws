// Translated from behavioral/sns__sqs/check_content_deduplicating_fifo_queue_keeps_identical_bodies_its_fifo_topic_sent_under_distinct_ids.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsShapedResources;
using PublishRequest = Amazon.SimpleNotificationService.Model.PublishRequest;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.content-deduplicating-fifo-queue-keeps-identical-bodies-its-fifo-topic-sent-under-distinct-ids</summary>
[Category("AwsEvaluationSuite")]
public sealed class ContentDeduplicatingFifoQueueKeepsIdenticalBodiesItsFifoTopicSentUnderDistinctIds
{
    private const string Check = "content-deduplicating-fifo-queue-keeps-identical-bodies-its-fifo-topic-sent-under-distinct-ids";

    /// <summary>
    /// SNS hands a FIFO queue the deduplication id of each publish, so a content-deduplicating queue
    /// keeps two identical raw bodies sent under distinct ids, while a content-based topic drops one.
    /// Reference: https://docs.aws.amazon.com/sns/latest/dg/fifo-message-dedup.html
    /// </summary>
    [Test]
    [KnownFidelityGap(FidelityGap.EmulatorBudget, "the check drains the queue until time_left() - 60 s, which is no time at all under the runner's 60-second emulator budget, so it gives up before its first receive")]
    [DisplayName("sns__sqs.content-deduplicating-fifo-queue-keeps-identical-bodies-its-fifo-topic-sent-under-distinct-ids")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var explicitArn = await ShapedFifoTopic(ctx, "sim2real-xsvc-cbdoff-", "false");
        var hashedArn = await ShapedFifoTopic(ctx, "sim2real-xsvc-cbdon-", "true");
        Ensure(explicitArn != hashedArn, "the two FIFO topics must have distinct TopicArns");

        var queueName = FidelityContext.UniqueName("sim2real-xsvc-cbdq-") + ".fifo";
        var (url, queueArn) = await QueueNamed(ctx, queueName, Check,
            new() { ["FifoQueue"] = "true", ["ContentBasedDeduplication"] = "true", ["VisibilityTimeout"] = "120" },
            urlMessage: u => $"CreateQueue: expected a QueueUrl ending /<account>/{queueName}, got {Py.Repr(u)}",
            arnMessage: a => $"sqs ARN of an unexpected shape for {Py.Repr(queueName)}: {Py.Repr(a)}", partition: "arn:aws");
        await ctx.Sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest
        {
            QueueUrl = url,
            Attributes = new()
            {
                ["Policy"] = $$"""
                    {"Version": "2012-10-17", "Statement": [{
                        "Effect": "Allow", "Principal": {"Service": "sns.amazonaws.com"},
                        "Action": "sqs:SendMessage", "Resource": "{{queueArn}}",
                        "Condition": {"ArnEquals": {"aws:SourceArn": ["{{explicitArn}}", "{{hashedArn}}"] } } }] }
                    """,
            },
        });

        foreach (var topic in new[] { explicitArn, hashedArn })
        {
            await Subscribe(ctx, topic, queueArn, new() { ["RawMessageDelivery"] = "true" });
        }

        var storedExplicit = (await TopicAttributes(ctx, explicitArn)).GetValueOrDefault("ContentBasedDeduplication");
        var storedHashed = (await TopicAttributes(ctx, hashedArn)).GetValueOrDefault("ContentBasedDeduplication");
        Ensure((storedExplicit, storedHashed) == ("false", "true"),
            $"ContentBasedDeduplication read back as {Py.Repr(storedExplicit)} and {Py.Repr(storedHashed)}, expected 'false' and 'true'");

        var sameBody = FidelityContext.UniqueName("identical-body-");
        foreach (var dedupId in new[] { "explicit-1", "explicit-2" })
        {
            await sns.PublishAsync(new PublishRequest
            {
                TopicArn = explicitArn, Message = sameBody, MessageGroupId = "explicit", MessageDeduplicationId = dedupId,
            });
        }

        await sns.PublishAsync(new PublishRequest
        {
            TopicArn = explicitArn, Message = "explicit-end", MessageGroupId = "explicit", MessageDeduplicationId = "explicit-3",
        });
        var hashedBody = FidelityContext.UniqueName("hashed-body-");
        for (var i = 0; i < 2; i++)
        {
            await sns.PublishAsync(new PublishRequest { TopicArn = hashedArn, Message = hashedBody, MessageGroupId = "hashed" });
        }

        await sns.PublishAsync(new PublishRequest { TopicArn = hashedArn, Message = "hashed-end", MessageGroupId = "hashed" });

        var received = await DrainUntil(ctx, url, ["explicit-end", "hashed-end"]);
        List<(string, string?)> Group(string name) => received
            .Where(m => m.Attributes?.GetValueOrDefault("MessageGroupId") == name)
            .Select(m => (m.Body, DedupIdOf(m))).ToList();

        // Within a group FIFO order holds, so a duplicate not ahead of the sentinel never arrives.
        List<(string, string?)> wantExplicit = [(sameBody, "explicit-1"), (sameBody, "explicit-2"), ("explicit-end", "explicit-3")];
        Ensure(Group("explicit").SequenceEqual(wantExplicit),
            $"explicit-id group at the content-deduplicating queue: expected {Py.Repr(wantExplicit)}, " +
            $"got {Py.Repr(Group("explicit"))}");
        List<(string, string?)> wantHashed = [(hashedBody, Sha256Hex(hashedBody)), ("hashed-end", Sha256Hex("hashed-end"))];
        Ensure(Group("hashed").SequenceEqual(wantHashed),
            "content-based topic group: expected one copy of the repeated body with the body's " +
            $"SHA-256 as its deduplication id, {Py.Repr(wantHashed)}, got {Py.Repr(Group("hashed"))}");
    }

    /// <summary>A FIFO topic whose TopicArn is this Region's and account's ARN for its name.</summary>
    private static async Task<string> ShapedFifoTopic(FidelityContext ctx, string prefix, string contentBased)
    {
        var name = FidelityContext.UniqueName(prefix) + ".fifo";
        var arn = await TopicNamed(ctx, name, Check, new() { ["FifoTopic"] = "true", ["ContentBasedDeduplication"] = contentBased });
        EnsureFullMatch(ArnPattern(ctx, "sns", name, "arn:aws"), arn, $"sns ARN of an unexpected shape for {Py.Repr(name)}: {Py.Repr(arn)}");
        return arn;
    }

    /// <summary>Every message received, deleted as read, until each sentinel body has arrived.</summary>
    private static async Task<List<Message>> DrainUntil(FidelityContext ctx, string url, HashSet<string> sentinels)
    {
        var seen = new List<Message>();
        var budget = Math.Min(120.0, TimeLeftOr900(ctx) - 60.0);
        var started = FidelityTime.StartNew();
        while (!sentinels.IsSubsetOf(seen.Select(m => m.Body)))
        {
            if (started.Elapsed.TotalSeconds > budget)
            {
                throw Fail($"sentinels {Py.Repr(SortedSet(sentinels))} not all delivered in time; got {Py.Repr(seen.Select(m => m.Body))}");
            }

            var batch = (await ctx.Sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2, MessageSystemAttributeNames = ["All"],
            })).Messages ?? [];
            foreach (var msg in batch)
            {
                seen.Add(msg);
                await ctx.Sqs.DeleteMessageAsync(url, msg.ReceiptHandle);
            }
        }

        return seen;
    }
}
