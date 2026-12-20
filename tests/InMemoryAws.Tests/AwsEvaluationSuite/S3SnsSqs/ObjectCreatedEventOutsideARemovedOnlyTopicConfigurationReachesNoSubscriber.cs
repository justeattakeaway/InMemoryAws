// Translated from behavioral/s3__sns__sqs/check_object_created_event_outside_a_removed_only_topic_configuration_reaches_no_subscriber.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json.Nodes;
using Amazon.S3.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3SnsSqs.S3TopicSubscribersKit;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3SnsSqs;

/// <summary>s3__sns__sqs.object-created-event-outside-a-removed-only-topic-configuration-reaches-no-subscriber</summary>
[Category("AwsEvaluationSuite")]
public sealed class ObjectCreatedEventOutsideARemovedOnlyTopicConfigurationReachesNoSubscriber
{
    private const string Check = "object-created-event-outside-a-removed-only-topic-configuration-reaches-no-subscriber";
    private const string Key = "outbound/manifest-12.json";
    private const string Body = "{\"lines\": 12}";

    /// <summary>
    /// A topic configuration for s3:ObjectRemoved:* sends no PutObject event to any subscriber of the
    /// topic, while the DeleteObject of the same key reaches every subscriber.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/notification-how-to-event-types-and-destinations.html
    /// </summary>
    [Test]
    [DisplayName("s3__sns__sqs.object-created-event-outside-a-removed-only-topic-configuration-reaches-no-subscriber")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var sqs = ctx.Sqs;

        var bucket = await Bucket(ctx, "sim2real-xsvc-rmonly-", Check);
        var topicArn = await Topic(ctx, "sim2real-xsvc-rmonly-", Check, bucket);
        var (rawUrl, rawArn) = await Queue(ctx, "sim2real-xsvc-rmonly-raw-", Check, topicArn);
        var (wrappedUrl, wrappedArn) = await Queue(ctx, "sim2real-xsvc-rmonly-env-", Check, topicArn);
        await Subscribe(ctx, topicArn, rawArn, raw: true);
        await Subscribe(ctx, topicArn, wrappedArn, raw: false);

        await s3.PutBucketNotificationAsync(new PutBucketNotificationRequest
        {
            BucketName = bucket,
            TopicConfigurations = [new TopicConfiguration { Id = "removals", Topic = topicArn, Events = ["s3:ObjectRemoved:*"] }],
        });
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, ContentBody = Body });
        await s3.DeleteObjectAsync(bucket, Key);
        var sentAt = FidelityTime.StartNew();

        // The removal event arriving on both subscriptions proves the chain delivers and measures its
        // latency; the hold below, scaled to that latency, is what bounds the absence.
        var (_, rawRecord) = await AwaitRecord(ctx, rawUrl, raw: true, Key);
        var (_, wrappedRecord) = await AwaitRecord(ctx, wrappedUrl, raw: false, Key);
        var latencyS = sentAt.Elapsed.TotalSeconds;
        foreach (var (label, record) in new[] { ("raw", rawRecord), ("enveloped", wrappedRecord) })
        {
            Ensure((string?)record["eventName"] == "ObjectRemoved:Delete", $"the first event on the {label} subscription for the key is {Py.Repr((string?)record["eventName"])}");
        }

        Ensure(JsonNode.DeepEquals(rawRecord, wrappedRecord), "the two subscribers received different removal records");

        // Hold both queues open for three times the measured delivery latency (at least 10 s): nothing
        // further for the key may arrive on either.
        var late = new List<string?>();
        var hold = FidelityTime.StartNew();
        var holdS = Math.Max(10.0, 3.0 * latencyS);
        while (hold.Elapsed.TotalSeconds < holdS)
        {
            foreach (var (url, raw) in new[] { (rawUrl, true), (wrappedUrl, false) })
            {
                var records = await Drain(sqs, url, raw);
                late.AddRange(records.Where(r => KeyOf(r) == Key).Select(r => (string?)r["eventName"]));
            }
        }

        Ensure(late.Count == 0, $"events outside the configured type reached a subscriber: {Py.Repr(late)}");

        // The queues' own counters agree: nothing waits and nothing is in flight on either.
        foreach (var (label, url) in new[] { ("raw", rawUrl), ("enveloped", wrappedUrl) })
        {
            var counts = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest
            {
                QueueUrl = url,
                AttributeNames = ["ApproximateNumberOfMessages", "ApproximateNumberOfMessagesNotVisible"],
            })).Attributes;
            Ensure(
                counts.Count == 2 && counts.GetValueOrDefault("ApproximateNumberOfMessages") == "0" && counts.GetValueOrDefault("ApproximateNumberOfMessagesNotVisible") == "0",
                $"the {label} queue still holds messages after the hold: {Py.Repr(counts)}");
        }
    }

    /// <summary><c>_drain(sqs, url, raw)</c>: every S3 record the queue holds right now, deleting what it reads.</summary>
    private static async Task<List<JsonObject>> Drain(Amazon.SQS.IAmazonSQS sqs, string url, bool raw)
    {
        var seen = new List<JsonObject>();
        var got = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 1 });
        foreach (var msg in got.Messages ?? [])
        {
            await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = msg.ReceiptHandle });
            seen.AddRange(S3Records(msg.Body, raw));
        }

        return seen;
    }
}
