// Translated from behavioral/s3__sns__sqs/check_object_created_event_fans_out_to_every_topic_subscriber.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json.Nodes;
using Amazon.S3.Model;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3SnsSqs.S3TopicSubscribersKit;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3SnsSqs;

/// <summary>s3__sns__sqs.object-created-event-fans-out-to-every-topic-subscriber</summary>
[Category("AwsEvaluationSuite")]
public sealed class ObjectCreatedEventFansOutToEveryTopicSubscriber
{
    private const string Check = "object-created-event-fans-out-to-every-topic-subscriber";
    private const string Key = "inbound/batch-0007.csv";
    private const string Body = "sku,qty\nA-1,3\nB-2,5\n";

    /// <summary>
    /// One PutObject on a bucket notifying an SNS topic reaches every SQS subscriber of the topic with
    /// the same S3 record, raw on the raw-delivery subscription and inside the envelope on the other.
    /// Reference: https://docs.aws.amazon.com/sns/latest/dg/sns-message-delivery.html
    /// </summary>
    [Test]
    [DisplayName("s3__sns__sqs.object-created-event-fans-out-to-every-topic-subscriber")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var sns = ctx.Sns;

        var bucket = await Bucket(ctx, "sim2real-xsvc-fan-", Check);
        var topicArn = await Topic(ctx, "sim2real-xsvc-fan-", Check, bucket);
        var (rawUrl, rawArn) = await Queue(ctx, "sim2real-xsvc-fan-raw-", Check, topicArn);
        var (wrappedUrl, wrappedArn) = await Queue(ctx, "sim2real-xsvc-fan-env-", Check, topicArn);
        var rawSub = await Subscribe(ctx, topicArn, rawArn, raw: true);
        var wrappedSub = await Subscribe(ctx, topicArn, wrappedArn, raw: false);

        var listed = new Dictionary<string, string>(StringComparer.Ordinal);
        string? token = null;
        do
        {
            var page = await sns.ListSubscriptionsByTopicAsync(new ListSubscriptionsByTopicRequest { TopicArn = topicArn, NextToken = token });
            foreach (var sub in page.Subscriptions ?? [])
            {
                listed[sub.SubscriptionArn] = sub.Endpoint;
            }

            token = page.NextToken;
        }
        while (!string.IsNullOrEmpty(token));
        Ensure(
            listed.Count == 2 && listed.GetValueOrDefault(rawSub) == rawArn && listed.GetValueOrDefault(wrappedSub) == wrappedArn,
            $"the topic lists {listed.Count} subscription(s), not exactly the two queue subscriptions");

        await s3.PutBucketNotificationAsync(new PutBucketNotificationRequest
        {
            BucketName = bucket,
            TopicConfigurations = [new TopicConfiguration { Id = "fan-out", Topic = topicArn, Events = ["s3:ObjectCreated:*"] }],
        });
        var etag = (await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, ContentBody = Body })).ETag.Trim('"');

        var (rawBody, rawRecord) = await AwaitRecord(ctx, rawUrl, raw: true, Key);
        var (wrappedBody, wrappedRecord) = await AwaitRecord(ctx, wrappedUrl, raw: false, Key);

        Ensure(
            JsonNode.DeepEquals(rawRecord, wrappedRecord),
            $"the two subscribers received different S3 records for one PutObject: {rawRecord.ToJsonString()} vs {wrappedRecord.ToJsonString()}");
        Ensure((string?)rawRecord["eventSource"] == "aws:s3", $"eventSource {Py.Repr((string?)rawRecord["eventSource"])}");
        Ensure((string?)rawRecord["eventName"] == "ObjectCreated:Put", $"eventName {Py.Repr((string?)rawRecord["eventName"])}");
        Ensure((string?)rawRecord["s3"]?["bucket"]?["name"] == bucket, "the record names another bucket");
        var obj = rawRecord["s3"]!["object"]!;
        var got = ((long?)obj["size"], (string?)obj["eTag"]);
        Ensure(got == (Body.Length, etag), $"the record's size and eTag ({got.Item1}, {Py.Repr(got.Item2)}) do not match the stored object");
        Ensure(!JsonNode.Parse(rawBody)!.AsObject().ContainsKey("Type"), "raw delivery still wrapped the event in an envelope");

        var envelope = JsonNode.Parse(wrappedBody)!.AsObject();
        Ensure((string?)envelope["Type"] == "Notification", $"envelope Type {Py.Repr((string?)envelope["Type"])}");
        Ensure((string?)envelope["TopicArn"] == topicArn, "the envelope names another topic");
        Ensure((string?)envelope["Subject"] == "Amazon S3 Notification", $"envelope Subject {Py.Repr((string?)envelope["Subject"])}");
    }
}
