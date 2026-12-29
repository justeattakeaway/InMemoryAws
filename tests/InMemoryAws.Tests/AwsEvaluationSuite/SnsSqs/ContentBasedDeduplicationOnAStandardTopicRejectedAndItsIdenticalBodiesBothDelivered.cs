// Translated from behavioral/sns__sqs/check_content_based_deduplication_on_a_standard_topic_rejected_and_its_identical_bodies_both_delivered.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsShapedResources;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.content-based-deduplication-on-a-standard-topic-rejected-and-its-identical-bodies-both-delivered</summary>
[Category("AwsEvaluationSuite")]
public sealed class ContentBasedDeduplicationOnAStandardTopicRejectedAndItsIdenticalBodiesBothDelivered
{
    private const string Check = "content-based-deduplication-on-a-standard-topic-rejected-and-its-identical-bodies-both-delivered";

    /// <summary>
    /// ContentBasedDeduplication applies only to FIFO topics: a FIFO topic takes it at create and at
    /// set, a standard topic refuses it at both, and delivers two identical bodies as two messages.
    /// Reference: https://docs.aws.amazon.com/sns/latest/api/API_CreateTopic.html
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.content-based-deduplication-on-a-standard-topic-rejected-and-its-identical-bodies-both-delivered")]
    [KnownFidelityGap(FidelityGap.EmulatorBudget, "the check receives until time_left() - 60 s, which is no time at all under the runner's 60-second emulator budget, so it gives up before its first ReceiveMessage")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var fifoName = FidelityContext.UniqueName("sim2real-xsvc-fifocbd-") + ".fifo";
        var fifoArn = await TopicNamed(ctx, fifoName, Check, new() { ["FifoTopic"] = "true", ["ContentBasedDeduplication"] = "true" });
        EnsureFullMatch(ArnPattern(ctx, "sns", fifoName, "arn:aws"), fifoArn,
            $"CreateTopic of the FIFO topic returned a TopicArn of an unexpected shape: {Py.Repr(fifoArn)}");
        var fifoCbd = (await TopicAttributes(ctx, fifoArn)).GetValueOrDefault("ContentBasedDeduplication");
        Ensure(fifoCbd == "true",
            $"a FIFO topic created with ContentBasedDeduplication=true must read it back as 'true', got {Py.Repr(fifoCbd)}");
        await sns.SetTopicAttributesAsync(new SetTopicAttributesRequest
        {
            TopicArn = fifoArn, AttributeName = "ContentBasedDeduplication", AttributeValue = "false",
        });
        fifoCbd = (await TopicAttributes(ctx, fifoArn)).GetValueOrDefault("ContentBasedDeduplication");
        Ensure(fifoCbd == "false",
            "SetTopicAttributes ContentBasedDeduplication=false on the FIFO topic must read back " +
            $"as 'false', got {Py.Repr(fifoCbd)}");

        var refusedName = FidelityContext.UniqueName("sim2real-xsvc-stdcbd-x-");
        var refusedArn = $"arn:aws:sns:{ctx.Region}:{ctx.Account}:{refusedName}";
        // Registered first so an unexpected acceptance is still deleted.
        ctx.OnCleanup(Teardown(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = refusedArn }), "NotFound"));
        var atCreate = await Refusal(() => sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = refusedName, Attributes = new() { ["ContentBasedDeduplication"] = "true" }, Tags = [new() { Key = "sim2real", Value = Check }],
        }));
        var wantCreate = ("InvalidParameter", "Invalid parameter: Attributes Reason: Unknown attribute ContentBasedDeduplication");
        Ensure(atCreate == wantCreate,
            "CreateTopic of a standard topic with ContentBasedDeduplication=true: expected " +
            $"{Py.Repr(wantCreate)}, got {Py.Repr(atCreate)}");
        var absent = await Refusal(() => sns.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = refusedArn }));
        var wantAbsent = ("NotFound", "Topic does not exist");
        Ensure(absent == wantAbsent,
            $"the refused CreateTopic must create nothing: expected {Py.Repr(wantAbsent)}, got {Py.Repr(absent)}");

        var topicName = FidelityContext.UniqueName("sim2real-xsvc-stdcbd-");
        var topicArn = await TopicNamed(ctx, topicName, Check);
        EnsureFullMatch(ArnPattern(ctx, "sns", topicName, "arn:aws"), topicArn,
            $"CreateTopic of the standard topic returned a TopicArn of an unexpected shape: {Py.Repr(topicArn)}");
        var atSet = await Refusal(() => sns.SetTopicAttributesAsync(new SetTopicAttributesRequest
        {
            TopicArn = topicArn, AttributeName = "ContentBasedDeduplication", AttributeValue = "true",
        }));
        var wantSet = ("InvalidParameter", "Invalid parameter: AttributeName");
        Ensure(atSet == wantSet,
            "SetTopicAttributes ContentBasedDeduplication=true on a standard topic: expected " +
            $"{Py.Repr(wantSet)}, got {Py.Repr(atSet)}");
        var attrs = await TopicAttributes(ctx, topicArn);
        Ensure(!attrs.ContainsKey("ContentBasedDeduplication"),
            $"the standard topic must stay without content-based deduplication, got {Py.Repr(attrs)}");

        var queueName = FidelityContext.UniqueName("sim2real-xsvc-stdcbd-q-");
        var (url, queueArn) = await QueueNamed(ctx, queueName, Check, new() { ["VisibilityTimeout"] = "120" },
            urlMessage: u => $"CreateQueue returned a QueueUrl not ending /<account>/{queueName}: {Py.Repr(u)}",
            arnMessage: a => $"GetQueueAttributes returned a QueueArn of an unexpected shape: {Py.Repr(a)}", partition: "arn:aws");
        await AllowTopic(ctx, url, queueArn, topicArn);
        await Subscribe(ctx, topicArn, queueArn);

        var body = FidelityContext.UniqueName("same-body-");
        var sent = new HashSet<string>();
        for (var i = 0; i < 2; i++)
        {
            sent.Add((await sns.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = body })).MessageId);
        }

        Ensure(sent.Count == 2, $"two publishes must return two distinct MessageIds, got {Py.Repr(sent)}");
        foreach (var id in sent)
        {
            EnsureFullMatch(UuidPattern, id, $"each Publish must return a UUID MessageId, got {Py.Repr(SortedSet(sent))}");
        }

        var delivered = new Dictionary<string, string>();
        var budget = Math.Min(120.0, TimeLeftOr900(ctx) - 60.0);
        var started = FidelityTime.StartNew();
        while (!sent.IsSubsetOf(delivered.Keys) && started.Elapsed.TotalSeconds < budget)
        {
            foreach (var envelope in await Envelopes(ctx, url, waitSeconds: 2))
            {
                delivered[(string)envelope["MessageId"]!] = (string)envelope["Message"]!;
            }
        }

        Ensure(sent.IsSubsetOf(delivered.Keys),
            "a standard topic does not deduplicate: both identical publishes must reach the queue; " +
            $"{sent.Except(delivered.Keys).Count()} of 2 never arrived");
        var carried = SortedSet(sent.Select(m => delivered[m]));
        Ensure(carried.SequenceEqual([body]),
            $"each delivered envelope must carry the published body {Py.Repr(body)}, got {Py.Repr(carried)}");
    }
}
