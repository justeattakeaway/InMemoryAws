// Translated from behavioral/sns__sqs/check_fifo_topic_envelope_at_the_fifo_queue_carries_the_publish_sequence_number.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using SnsMessageAttributeValue = Amazon.SimpleNotificationService.Model.MessageAttributeValue;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.fifo-topic-envelope-at-the-fifo-queue-carries-the-publish-sequence-number</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoTopicEnvelopeAtTheFifoQueueCarriesThePublishSequenceNumber
{
    private const string Check = "fifo-topic-envelope-at-the-fifo-queue-carries-the-publish-sequence-number";

    private static readonly Regex Sequence = new(@"^\d{20,}$");

    /// <summary>
    /// Each notification a FIFO topic delivers to a FIFO queue carries the MessageId and the
    /// SequenceNumber that Publish returned, its attributes, and the publish's message group.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.fifo-topic-envelope-at-the-fifo-queue-carries-the-publish-sequence-number")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var sqs = ctx.Sqs;

        var @base = FidelityContext.UniqueName("sim2real-xsvc-env-");
        var topicArn = (await sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = @base + ".fifo",
            Attributes = new() { ["FifoTopic"] = "true", ["ContentBasedDeduplication"] = "true" },
            Tags = [new() { Key = "sim2real", Value = "sns-fifo-envelope" }],
        })).TopicArn;
        ctx.OnCleanup(Teardown(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = topicArn }), "NotFound"));

        var queueUrl = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = @base + "-q.fifo", Attributes = new() { ["FifoQueue"] = "true" }, Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(queueUrl), "AWS.SimpleQueueService.NonExistentQueue"));
        var queueArn = await QueueArn(ctx, queueUrl);
        await AllowTopic(ctx, queueUrl, queueArn, topicArn);
        await Subscribe(ctx, topicArn, queueArn);

        var published = new List<(string Body, string Region, PublishResponse Resp)>();
        foreach (var (body, region) in new[] { ("picked", "north"), ("packed", "south") })
        {
            var resp = await sns.PublishAsync(new PublishRequest
            {
                TopicArn = topicArn, Message = body, MessageGroupId = "warehouse",
                MessageAttributes = new() { ["region"] = new SnsMessageAttributeValue { DataType = "String", StringValue = region } },
            });
            Ensure(LowercaseUuid.IsMatch(resp.MessageId ?? ""), $"Publish MessageId {Py.Repr(resp.MessageId)} for {Py.Repr(body)} is not a lowercase UUID");
            Ensure(Sequence.IsMatch(resp.SequenceNumber ?? ""), $"Publish SequenceNumber {Py.Repr(resp.SequenceNumber)} for {Py.Repr(body)} is not 20+ digits");
            published.Add((body, region, resp));
        }

        Ensure(published[0].Resp.MessageId != published[1].Resp.MessageId, "two publishes returned the same MessageId");

        var seen = await Collect(ctx, queueUrl, 2, 120.0);
        var envelopes = seen.Select(m => JsonNode.Parse(m.Body)!.AsObject()).ToList();
        foreach (var ((body, region, resp), env, msg) in published.Zip(envelopes, seen))
        {
            Ensure(Get(env, "Type") == "Notification", $"envelope Type {Py.Repr(Get(env, "Type"))}");
            Ensure(Get(env, "TopicArn") == topicArn, "envelope TopicArn is not the publishing topic");
            Ensure(Get(env, "Message") == body, $"envelope Message {Py.Repr(Get(env, "Message"))}, expected {Py.Repr(body)}");
            Ensure(Get(env, "MessageId") == resp.MessageId, $"envelope MessageId differs from the Publish response for {Py.Repr(body)}");
            Ensure(Get(env, "SequenceNumber") == resp.SequenceNumber,
                $"envelope SequenceNumber {Py.Repr(Get(env, "SequenceNumber"))} != published " +
                $"{Py.Repr(resp.SequenceNumber)} for {Py.Repr(body)}");
            var attrs = env["MessageAttributes"] ?? new JsonObject();
            var want = new JsonObject { ["region"] = new JsonObject { ["Type"] = "String", ["Value"] = region } };
            Ensure(JsonNode.DeepEquals(attrs, want),
                $"envelope MessageAttributes {Py.Repr(JsonDocument.Parse(attrs.ToJsonString()).RootElement)} for {Py.Repr(body)}");
            var group = msg.Attributes?.GetValueOrDefault("MessageGroupId");
            Ensure(group == "warehouse", $"queue message group {Py.Repr(group)}, expected 'warehouse'");
        }

        var firstSeq = BigInteger.Parse(published[0].Resp.SequenceNumber, System.Globalization.CultureInfo.InvariantCulture);
        var secondSeq = BigInteger.Parse(published[1].Resp.SequenceNumber, System.Globalization.CultureInfo.InvariantCulture);
        Ensure(firstSeq < secondSeq, $"sequence numbers {firstSeq} then {secondSeq} do not increase within the group");
    }

    /// <summary>Receive and delete messages from <paramref name="url"/> until <paramref name="count"/> have arrived, in arrival order.</summary>
    private static async Task<List<Message>> Collect(FidelityContext ctx, string url, int count, double budgetS)
    {
        var sqs = ctx.Sqs;
        var seen = new List<Message>();
        var deadline = FidelityTime.StartNew();
        while (seen.Count < count && deadline.Elapsed < TimeSpan.FromSeconds(budgetS))
        {
            var messages = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 5, MessageSystemAttributeNames = ["All"],
            })).Messages ?? [];
            foreach (var m in messages)
            {
                seen.Add(m);
                await sqs.DeleteMessageAsync(url, m.ReceiptHandle);
            }
        }

        Ensure(seen.Count == count, $"expected {count} deliveries in {budgetS:F0}s, got {seen.Count}");
        return seen;
    }
}
