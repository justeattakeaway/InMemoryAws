// Translated from behavioral/s3__sns__sqs/check_s3_sns_filter_policy_needs_messagebody_scope_without_attributes.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Net;
using System.Text.Json.Nodes;
using Amazon.S3.Model;
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3SnsSqs;

/// <summary>s3__sns__sqs.s3-sns-filter-policy-needs-messagebody-scope-without-attributes</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3SnsFilterPolicyNeedsMessagebodyScopeWithoutAttributes
{
    private const string Check = "s3-sns-filter-policy-needs-messagebody-scope-without-attributes";

    /// <summary>
    /// A bucket's SNS notification carries no SNS message attributes, so a subscription filter policy
    /// scoped to MessageAttributes never matches it and the subscriber never sees the event, while the
    /// identical filter scoped to MessageBody matches the JSON payload and delivers it.
    /// </summary>
    [Test]
    [DisplayName("s3__sns__sqs.s3-sns-filter-policy-needs-messagebody-scope-without-attributes")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var sns = ctx.Sns;
        var sqs = ctx.Sqs;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-xsvc-bkt-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        var bucketArn = $"arn:aws:s3:::{bucket}";
        var topicArn = await NewTopic(ctx, bucketArn);

        var (attrQueueUrl, attrQueueArn) = await NewQueue(ctx, topicArn);
        var (bodyQueueUrl, bodyQueueArn) = await NewQueue(ctx, topicArn);

        var attrFilter = new JsonObject { ["eventName"] = new JsonArray(new JsonObject { ["prefix"] = "ObjectCreated" }) }.ToJsonString();
        var attrSubArn = (await sns.SubscribeAsync(new SubscribeRequest
        {
            TopicArn = topicArn,
            Protocol = "sqs",
            Endpoint = attrQueueArn,
            Attributes = new() { ["FilterPolicy"] = attrFilter, ["FilterPolicyScope"] = "MessageAttributes" },
            ReturnSubscriptionArn = true,
        })).SubscriptionArn;
        ctx.OnCleanup(S3SnsTeardown.Tolerant(() => sns.UnsubscribeAsync(attrSubArn), "NotFound"));

        var bodyFilter = new JsonObject
        {
            ["Records"] = new JsonObject { ["eventName"] = new JsonArray(new JsonObject { ["prefix"] = "ObjectCreated:" }) },
        }.ToJsonString();
        var bodySubArn = (await sns.SubscribeAsync(new SubscribeRequest
        {
            TopicArn = topicArn,
            Protocol = "sqs",
            Endpoint = bodyQueueArn,
            Attributes = new() { ["FilterPolicy"] = bodyFilter, ["FilterPolicyScope"] = "MessageBody" },
            ReturnSubscriptionArn = true,
        })).SubscriptionArn;
        ctx.OnCleanup(S3SnsTeardown.Tolerant(() => sns.UnsubscribeAsync(bodySubArn), "NotFound"));

        await s3.PutBucketNotificationAsync(new PutBucketNotificationRequest
        {
            BucketName = bucket,
            TopicConfigurations = [new TopicConfiguration { Topic = topicArn, Events = ["s3:ObjectCreated:*"] }],
        });

        var key = $"{Check}/triggering-object.txt";
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "sim2real-payload" });

        var first = await FirstRecords(() => ReceiveRecords(sqs, bodyQueueUrl));
        Ensure(
            first.Contains(("ObjectCreated:Put", key)),
            $"the MessageBody-scoped subscription should have received ('ObjectCreated:Put', {Py.Repr(key)}); got {Py.Repr(first)}");

        // Ordered control: published after the S3 event already fanned out, carrying the attribute
        // the filter asks for. The attribute-scoped queue must receive it, and nothing but it.
        const string controlNote = "direct-control-publish";
        await sns.PublishAsync(new PublishRequest
        {
            TopicArn = topicArn,
            Message = new JsonObject { ["note"] = controlNote }.ToJsonString(),
            MessageAttributes = new() { ["eventName"] = new Amazon.SimpleNotificationService.Model.MessageAttributeValue { DataType = "String", StringValue = "ObjectCreated:Put" } },
        });

        static bool IsControl(JsonObject envelope) =>
            JsonNode.Parse((string)envelope["Message"]!) is JsonObject message
            && message.Count == 1
            && (string?)message["note"] == controlNote;

        var received = await DrainUntil(sqs, attrQueueUrl, IsControl);
        var strays = received.Where(m => !IsControl(m)).Select(m => (string?)m["Message"]).ToList();
        Ensure(
            strays.Count == 0,
            $"the MessageAttributes-scoped subscription should never see an S3-originated event (S3 sets no SNS message attributes), but before the control it received {Py.Repr(strays)}");
    }

    /// <summary><c>_new_topic</c>: a topic S3 may publish to for <paramref name="bucketArn"/>.</summary>
    private static async Task<string> NewTopic(FidelityContext ctx, string bucketArn)
    {
        var sns = ctx.Sns;
        var topicArn = (await sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = FidelityContext.UniqueName("sim2real-xsvc-t-"),
            Tags = [new Amazon.SimpleNotificationService.Model.Tag { Key = "sim2real", Value = Check }],
        })).TopicArn;
        ctx.OnCleanup(S3SnsTeardown.Tolerant(() => sns.DeleteTopicAsync(topicArn), "NotFound"));
        var policy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["Service"] = "s3.amazonaws.com" },
                ["Action"] = "SNS:Publish",
                ["Resource"] = topicArn,
                ["Condition"] = new JsonObject { ["ArnEquals"] = new JsonObject { ["aws:SourceArn"] = bucketArn } },
            }),
        };
        await sns.SetTopicAttributesAsync(topicArn, "Policy", policy.ToJsonString());
        return topicArn;
    }

    /// <summary><c>_new_queue</c>: a queue SNS may deliver to from <paramref name="topicArn"/>.</summary>
    private static async Task<(string Url, string Arn)> NewQueue(FidelityContext ctx, string topicArn)
    {
        var sqs = ctx.Sqs;
        var queueUrl = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = FidelityContext.UniqueName("sim2real-xsvc-q-") })).QueueUrl;
        ctx.OnCleanup(S3SnsTeardown.Tolerant(() => sqs.DeleteQueueAsync(queueUrl), "AWS.SimpleQueueService.NonExistentQueue", "QueueDoesNotExist"));
        await sqs.TagQueueAsync(new TagQueueRequest { QueueUrl = queueUrl, Tags = new() { ["sim2real"] = Check } });
        var queueArn = await S3Fidelity.NotificationQueueArn(sqs, queueUrl);
        await S3NotificationRuleChecks.AllowService(sqs, queueUrl, queueArn, "sns.amazonaws.com", topicArn);
        return (queueUrl, queueArn);
    }

    /// <summary>
    /// <c>_receive_records</c>: every non-test S3 event record waiting on the queue, deleted as read. Delivery
    /// is the un-raw SNS envelope, so the S3 event JSON is the string under its <c>Message</c> field.
    /// </summary>
    private static async Task<List<(string EventName, string Key)>> ReceiveRecords(IAmazonSQS sqs, string queueUrl)
    {
        var output = new List<(string, string)>();
        var response = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = queueUrl, MaxNumberOfMessages = 10, WaitTimeSeconds = 1 });
        foreach (var message in response.Messages ?? [])
        {
            await sqs.DeleteMessageAsync(queueUrl, message.ReceiptHandle);
            var envelope = JsonNode.Parse(message.Body)!.AsObject();
            var inner = JsonNode.Parse((string)envelope["Message"]!)!.AsObject();
            if ((string?)inner["Event"] == "s3:TestEvent")
            {
                continue;
            }

            foreach (var record in (inner["Records"] as JsonArray ?? []).OfType<JsonObject>())
            {
                // unquote_plus
                output.Add(((string)record["eventName"]!, WebUtility.UrlDecode(S3Fidelity.RecordKey(record))));
            }
        }

        return output;
    }

    /// <summary><c>_receive_raw</c>: every message body waiting on the queue, deleted as read.</summary>
    private static async Task<List<JsonObject>> ReceiveRaw(IAmazonSQS sqs, string queueUrl)
    {
        var output = new List<JsonObject>();
        var response = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = queueUrl, MaxNumberOfMessages = 10, WaitTimeSeconds = 1 });
        foreach (var message in response.Messages ?? [])
        {
            await sqs.DeleteMessageAsync(queueUrl, message.ReceiptHandle);
            output.Add(JsonNode.Parse(message.Body)!.AsObject());
        }

        return output;
    }

    /// <summary><c>_first_records</c>: the first non-empty result of <paramref name="observe"/>.</summary>
    private static async Task<List<(string EventName, string Key)>> FirstRecords(Func<Task<List<(string EventName, string Key)>>> observe, double budgetSeconds = 120.0, double pollSeconds = 2.0)
    {
        var started = FidelityTime.StartNew();
        while (true)
        {
            var result = await observe();
            if (result.Count > 0)
            {
                return result;
            }

            if (started.Elapsed.TotalSeconds > budgetSeconds)
            {
                throw Fail($"the positive control saw nothing in {budgetSeconds}s");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(pollSeconds));
        }
    }

    /// <summary><c>_drain_until</c>: every SNS envelope read from the queue up to and including the first marker.</summary>
    private static async Task<List<JsonObject>> DrainUntil(IAmazonSQS sqs, string queueUrl, Func<JsonObject, bool> isMarker, double budgetSeconds = 90.0)
    {
        var started = FidelityTime.StartNew();
        var seen = new List<JsonObject>();
        while (true)
        {
            var batch = await ReceiveRaw(sqs, queueUrl);
            seen.AddRange(batch);
            if (batch.Exists(m => isMarker(m)))
            {
                return seen;
            }

            if (started.Elapsed.TotalSeconds > budgetSeconds)
            {
                throw Fail($"the ordered control never reached {queueUrl} in {budgetSeconds}s; saw {Py.Repr(seen.Select(m => m.ToJsonString()).ToList())}");
            }
        }
    }
}
