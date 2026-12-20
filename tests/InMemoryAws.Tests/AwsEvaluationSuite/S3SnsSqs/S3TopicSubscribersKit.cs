using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3SnsSqs;

/// <summary>
/// The helpers the S3 to SNS to SQS subscriber checks share: a tagged bucket, a topic only that
/// bucket may publish to, queues that accept only that topic, raw or enveloped subscriptions, and
/// reading the S3 records the queues receive.
/// </summary>
internal static class S3TopicSubscribersKit
{
    /// <summary><c>_bucket(ctx, s3)</c>: a bucket of the check's own, tagged, emptied and deleted at the end.</summary>
    public static async Task<string> Bucket(FidelityContext ctx, string prefix, string check)
    {
        var name = await S3Fidelity.CreateBucket(ctx, prefix);
        await S3Fidelity.TagBucket(ctx.S3, name, check);
        return name;
    }

    /// <summary><c>_topic(ctx, sns, bucket)</c>: a standard topic that only this bucket, in this account, may publish to.</summary>
    public static async Task<string> Topic(FidelityContext ctx, string prefix, string check, string bucket)
    {
        var sns = ctx.Sns;
        var arn = (await sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = FidelityContext.UniqueName(prefix),
            Tags = [new Amazon.SimpleNotificationService.Model.Tag { Key = "sim2real", Value = check }],
        })).TopicArn;
        ctx.OnCleanup(EventsFidelity.Teardown(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = arn }), "NotFound"));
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
        await sns.SetTopicAttributesAsync(new SetTopicAttributesRequest { TopicArn = arn, AttributeName = "Policy", AttributeValue = policy.ToJsonString() });
        return arn;
    }

    /// <summary><c>_queue(ctx, sqs, topic_arn, label)</c>: a queue that accepts deliveries from the one topic; returns (url, arn).</summary>
    public static async Task<(string Url, string Arn)> Queue(FidelityContext ctx, string prefix, string check, string topicArn)
    {
        var (url, arn) = await EventsFidelity.CreateQueue(ctx, prefix, check);
        var policy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["Service"] = "sns.amazonaws.com" },
                ["Action"] = "sqs:SendMessage",
                ["Resource"] = arn,
                ["Condition"] = new JsonObject { ["ArnEquals"] = new JsonObject { ["aws:SourceArn"] = topicArn } },
            }),
        };
        await ctx.Sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest { QueueUrl = url, Attributes = new() { ["Policy"] = policy.ToJsonString() } });
        return (url, arn);
    }

    /// <summary><c>_subscribe(ctx, sns, topic_arn, queue_arn, raw)</c>.</summary>
    public static async Task<string> Subscribe(FidelityContext ctx, string topicArn, string queueArn, bool raw)
    {
        var sns = ctx.Sns;
        var sub = (await sns.SubscribeAsync(new SubscribeRequest
        {
            TopicArn = topicArn,
            Protocol = "sqs",
            Endpoint = queueArn,
            Attributes = new() { ["RawMessageDelivery"] = raw ? "true" : "false" },
            ReturnSubscriptionArn = true,
        })).SubscriptionArn;
        ctx.OnCleanup(EventsFidelity.Teardown(() => sns.UnsubscribeAsync(new UnsubscribeRequest { SubscriptionArn = sub }), "NotFound"));
        return sub;
    }

    /// <summary><c>_s3_records(body, raw)</c>: the S3 event records a delivered body carries; an S3 test event carries none.</summary>
    public static List<JsonObject> S3Records(string body, bool raw)
    {
        var doc = JsonNode.Parse(body)!.AsObject();
        if (!raw)
        {
            doc = JsonNode.Parse((string)doc["Message"]!)!.AsObject();
        }

        return doc["Records"] is JsonArray records ? [.. records.Select(r => r!.AsObject())] : [];
    }

    /// <summary><c>record["s3"]["object"]["key"]</c>.</summary>
    public static string? KeyOf(JsonObject record) => (string?)record["s3"]?["object"]?["key"];

    /// <summary><c>_await_record(ctx, sqs, url, raw, key)</c>: receive until a record for the key arrives; returns (that message body, the record).</summary>
    public static async Task<(string Body, JsonObject Record)> AwaitRecord(FidelityContext ctx, string url, bool raw, string key, double capS = 120.0)
    {
        var sqs = ctx.Sqs;
        var limit = Math.Max(1.0, Math.Min(capS, ctx.TimeLeftSeconds - 5.0));
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var got = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2 });
            foreach (var msg in got.Messages ?? [])
            {
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = msg.ReceiptHandle });
                foreach (var record in S3Records(msg.Body, raw))
                {
                    if (KeyOf(record) == key)
                    {
                        return (msg.Body, record);
                    }
                }
            }

            if (clock.Elapsed.TotalSeconds >= limit)
            {
                throw Fail($"no event for {Py.Repr(key)} reached the queue within {capS:F0}s");
            }
        }
    }
}
