// Translated from behavioral/s3/check_notification_same_event_to_queue_and_topic_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.S3;
using Amazon.S3.Model;
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.notification-same-event-to-queue-and-topic-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class NotificationSameEventToQueueAndTopicRejected
{
    private const string Check = "notification-same-event-to-queue-and-topic-rejected";

    /// <summary>
    /// A queue and a topic on the same event type with no filter are refused and the stored
    /// configuration is unchanged, while the same pair with disjoint prefixes is accepted and an
    /// object under the queue's prefix is delivered to the queue.
    /// </summary>
    [Test]
    [DisplayName("s3.notification-same-event-to-queue-and-topic-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var sqs = ctx.Sqs;
        var sns = ctx.Sns;
        var bucket = FidelityContext.UniqueName("sim2real-ntfb-");

        // Destinations first, so their teardown runs after the bucket and its configuration are gone.
        var (url, queueArn) = await S3Fidelity.GrantedEventQueue(
            ctx, "sim2real-ntfq-", $"arn:aws:s3:::{bucket}", "ArnLike", new Dictionary<string, string> { ["sim2real"] = Check });
        var topicArn = await TopicFor(ctx, bucket);
        await s3.PutBucketAsync(new PutBucketRequest
        {
            BucketName = bucket,
            UseClientRegion = false,
            PutBucketConfiguration = new PutBucketConfiguration { LocationConstraint = new BucketLocationConstraint(ctx.Region) },
        });
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, bucket));
        await S3Fidelity.TagBucket(s3, bucket, Check);

        await Apply(s3, bucket, queueArn, null);
        var shape = await Shape(s3, bucket);
        Ensure(shape == "(['to-queue'], [])", $"queue-only config reads {shape}");

        var got = await S3Fidelity.ErrorPair(() => Apply(s3, bucket, queueArn, topicArn), "the configuration was expected to be refused");
        Ensure(
            got == ("InvalidArgument", "Configurations overlap. Configurations on the same bucket cannot share a common event type."),
            $"the queue and topic on one event gave {S3Fidelity.Repr(got)}");
        shape = await Shape(s3, bucket);
        Ensure(shape == "(['to-queue'], [])", $"after the refusal the configuration reads {shape}");

        await Apply(s3, bucket, queueArn, topicArn, queuePrefix: "inbox/", topicPrefix: "outbox/");
        shape = await Shape(s3, bucket);
        Ensure(shape == "(['to-queue'], ['to-topic'])", $"disjoint prefixes stored {shape}");

        const string key = "inbox/arrival.txt";
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "routed to the queue" });
        var records = await KeyDelivered(ctx, sqs, url, key);
        var mine = records.Where(r => S3Fidelity.RecordKey(r) == key).ToList();
        var configurationId = (string?)mine[0]["s3"]!["configurationId"];
        Ensure(configurationId == "to-queue", $"the record names configuration {Py.Repr(configurationId)}");
        var eventName = (string?)mine[0]["eventName"];
        Ensure(eventName == "ObjectCreated:Put", $"event {Py.Repr(eventName)}");
    }

    /// <summary><c>_topic_for(ctx, sns, bucket)</c>: a topic whose policy lets this bucket's S3 events publish to it.</summary>
    private static async Task<string> TopicFor(FidelityContext ctx, string bucket)
    {
        var sns = ctx.Sns;
        var arn = (await sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = FidelityContext.UniqueName("sim2real-ntft-"),
            Tags = [new Amazon.SimpleNotificationService.Model.Tag { Key = "sim2real", Value = Check }],
        })).TopicArn;
        ctx.OnCleanup(() => S3Fidelity.NotificationDeleteTopic(sns, arn));
        var policy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["Service"] = "s3.amazonaws.com" },
                ["Action"] = "SNS:Publish",
                ["Resource"] = arn,
                ["Condition"] = new JsonObject
                {
                    ["ArnLike"] = new JsonObject { ["aws:SourceArn"] = $"arn:aws:s3:::{bucket}" },
                    ["StringEquals"] = new JsonObject { ["aws:SourceAccount"] = ctx.Account },
                },
            }),
        };
        await sns.SetTopicAttributesAsync(arn, "Policy", policy.ToJsonString());
        return arn;
    }

    /// <summary><c>_apply(...)</c>: the queue rule, and the topic rule when given, each filtered by its optional prefix.</summary>
    private static Task Apply(IAmazonS3 s3, string bucket, string queueArn, string? topicArn, string? queuePrefix = null, string? topicPrefix = null)
    {
        static Amazon.S3.Model.Filter? Entry(string? prefix) =>
            prefix is null ? null : new Amazon.S3.Model.Filter { S3KeyFilter = new S3KeyFilter { FilterRules = [new FilterRule { Name = "prefix", Value = prefix }] } };

        var request = new PutBucketNotificationRequest
        {
            BucketName = bucket,
            QueueConfigurations = [new QueueConfiguration { Id = "to-queue", Queue = queueArn, Events = [EventType.ObjectCreatedAll], Filter = Entry(queuePrefix) }],
        };
        if (topicArn is not null)
        {
            request.TopicConfigurations = [new TopicConfiguration { Id = "to-topic", Topic = topicArn, Events = [EventType.ObjectCreatedAll], Filter = Entry(topicPrefix) }];
        }

        return s3.PutBucketNotificationAsync(request);
    }

    /// <summary><c>_shape(s3, bucket)</c>: the stored queue and topic configuration ids, sorted, as Python's repr.</summary>
    private static async Task<string> Shape(IAmazonS3 s3, string bucket)
    {
        var current = await s3.GetBucketNotificationAsync(new GetBucketNotificationRequest { BucketName = bucket });
        var queues = (current.QueueConfigurations ?? []).Select(c => c.Id).Order(StringComparer.Ordinal).ToList();
        var topics = (current.TopicConfigurations ?? []).Select(c => c.Id).Order(StringComparer.Ordinal).ToList();
        return $"({Py.Repr(queues)}, {Py.Repr(topics)})";
    }

    /// <summary><c>_key_delivered(ctx, sqs, url, key)</c>: polls the queue until an S3 record for <paramref name="key"/> arrives.</summary>
    private static async Task<List<JsonObject>> KeyDelivered(FidelityContext ctx, IAmazonSQS sqs, string url, string key)
    {
        var left = ctx.TimeLeftSeconds;
        var budget = Math.Max(10.0, Math.Min(90.0, left - 30.0));
        var elapsed = FidelityTime.StartNew();
        while (elapsed.Elapsed.TotalSeconds < budget)
        {
            var batch = await sqs.ReceiveMessageAsync(new Amazon.SQS.Model.ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 5 });
            foreach (var message in batch.Messages ?? [])
            {
                var records = (JsonNode.Parse(message.Body)?["Records"] as JsonArray)?.OfType<JsonObject>().ToList() ?? [];
                if (records.Any(r => S3Fidelity.RecordKey(r) == key))
                {
                    return records;
                }
            }
        }

        throw Fail($"no ObjectCreated record for {Py.Repr(key)} reached the queue in time");
    }
}
