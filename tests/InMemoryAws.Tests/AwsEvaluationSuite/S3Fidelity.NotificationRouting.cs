using System.Text.Json.Nodes;
using Amazon.S3;
using Amazon.S3.Model;
using Amazon.SQS;
using Amazon.SQS.Model;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// What the notification routing checks (rules that overlap or route by prefix, suffix and event
/// type) share: a queue that grants this bucket's S3 events, a queue rule, the stored rules, and
/// reading and deleting the event records a queue holds.
/// </summary>
public static partial class S3Fidelity
{
    /// <summary>
    /// The checks' <c>_queue(ctx, sqs, bucket)</c>: a queue (deleted at cleanup) whose policy lets
    /// <c>s3.amazonaws.com</c> send to it for <paramref name="sourceArn"/> under
    /// <paramref name="condition"/> (<c>ArnLike</c> or <c>ArnEquals</c>), from this account only.
    /// Returns its URL and ARN.
    /// </summary>
    public static async Task<(string Url, string Arn)> GrantedEventQueue(
        FidelityContext ctx, string namePrefix, string sourceArn, string condition = "ArnLike", Dictionary<string, string>? tags = null)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = FidelityContext.UniqueName(namePrefix), Tags = tags })).QueueUrl;
        ctx.OnCleanup(() => NotificationDeleteQueue(sqs, url));
        var arn = await NotificationQueueArn(sqs, url);
        var policy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["Service"] = "s3.amazonaws.com" },
                ["Action"] = "sqs:SendMessage",
                ["Resource"] = arn,
                ["Condition"] = new JsonObject
                {
                    [condition] = new JsonObject { ["aws:SourceArn"] = sourceArn },
                    ["StringEquals"] = new JsonObject { ["aws:SourceAccount"] = ctx.Account },
                },
            }),
        };
        await sqs.SetQueueAttributesAsync(url, new Dictionary<string, string> { ["Policy"] = policy.ToJsonString() });
        return (url, arn);
    }

    /// <summary>
    /// A queue rule: <c>{"Id": id, "QueueArn": arn, "Events": events, "Filter": {"Key": {"FilterRules": [...]}}}</c>,
    /// with no filter when <paramref name="filterRules"/> is empty.
    /// </summary>
    public static QueueConfiguration QueueRule(string id, string queueArn, IEnumerable<string> events, params (string Name, string Value)[] filterRules)
    {
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(filterRules);
        var rule = new QueueConfiguration { Id = id, Queue = queueArn, Events = [.. events.Select(e => new EventType(e))] };
        if (filterRules.Length > 0)
        {
            rule.Filter = new Filter { S3KeyFilter = new S3KeyFilter { FilterRules = [.. filterRules.Select(r => new FilterRule { Name = r.Name, Value = r.Value })] } };
        }

        return rule;
    }

    /// <summary><c>s3.put_bucket_notification_configuration(Bucket=..., NotificationConfiguration={"QueueConfigurations": rules})</c>.</summary>
    public static Task PutQueueRules(IAmazonS3 s3, string bucket, IEnumerable<QueueConfiguration> rules)
    {
        ArgumentNullException.ThrowIfNull(s3);
        return s3.PutBucketNotificationAsync(new PutBucketNotificationRequest { BucketName = bucket, QueueConfigurations = [.. rules] });
    }

    /// <summary>
    /// The checks' <c>_install</c>: puts <paramref name="rules"/>, retrying with backoff (1 s doubling to
    /// 16 s, at most 10 attempts, within <paramref name="budgetSeconds"/>) only while S3 answers
    /// "Unable to validate the following destination configurations", as it does until a new queue
    /// policy is visible to its destination test.
    /// </summary>
    public static async Task PutQueueRulesOnceValidated(IAmazonS3 s3, string bucket, IReadOnlyList<QueueConfiguration> rules, double budgetSeconds)
    {
        var elapsed = FidelityTime.StartNew();
        var delay = 1.0;
        for (var attempt = 0; attempt < 10; attempt++)
        {
            var error = await FidelityContext.CaptureError(() => PutQueueRules(s3, bucket, rules));
            if (error is null)
            {
                return;
            }

            if (error.Message?.Contains("Unable to validate the following destination configurations", StringComparison.Ordinal) != true
                || elapsed.Elapsed.TotalSeconds > budgetSeconds)
            {
                throw error.Exception;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(delay));
            delay = Math.Min(delay * 2, 16.0);
        }

        throw FidelityAssert.Fail("queue destinations were still not validated after 10 attempts");
    }

    /// <summary><c>s3.get_bucket_notification_configuration(Bucket=...).get("QueueConfigurations", [])</c>.</summary>
    public static async Task<List<QueueConfiguration>> StoredQueueRules(IAmazonS3 s3, string bucket)
    {
        ArgumentNullException.ThrowIfNull(s3);
        var stored = await s3.GetBucketNotificationAsync(new GetBucketNotificationRequest { BucketName = bucket });
        return stored.QueueConfigurations ?? [];
    }

    /// <summary>A stored rule's filter rules as <c>(name, value)</c> pairs, in order.</summary>
    public static List<(string Name, string Value)> FilterRulesOf(QueueConfiguration rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        return [.. (rule.Filter?.S3KeyFilter?.FilterRules ?? []).Select(r => ((string)r.Name, r.Value))];
    }

    /// <summary>
    /// One receive from <paramref name="queueUrl"/>: every S3 event record of the messages it returns
    /// (<c>body.get("Records", [])</c>, so test events add none), deleting each message read.
    /// </summary>
    public static async Task<List<JsonObject>> ReceiveEventRecords(IAmazonSQS sqs, string queueUrl, int waitSeconds)
    {
        ArgumentNullException.ThrowIfNull(sqs);
        var records = new List<JsonObject>();
        var received = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = queueUrl, MaxNumberOfMessages = 10, WaitTimeSeconds = waitSeconds });
        foreach (var message in received.Messages ?? [])
        {
            if (JsonNode.Parse(message.Body) is JsonObject body && body["Records"] is JsonArray found)
            {
                records.AddRange(found.OfType<JsonObject>());
            }

            await sqs.DeleteMessageAsync(queueUrl, message.ReceiptHandle);
        }

        return records;
    }

    /// <summary><c>rec["s3"]["object"]["key"]</c>.</summary>
    public static string RecordKey(JsonObject record)
    {
        ArgumentNullException.ThrowIfNull(record);
        return (string)record["s3"]!["object"]!["key"]!;
    }

    /// <summary>Messages the queue still holds, visible or in flight.</summary>
    public static async Task<int> HeldMessages(IAmazonSQS sqs, string queueUrl)
    {
        ArgumentNullException.ThrowIfNull(sqs);
        var attributes = await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest
        {
            QueueUrl = queueUrl,
            AttributeNames = ["ApproximateNumberOfMessages", "ApproximateNumberOfMessagesNotVisible"],
        });
        return int.Parse(attributes.Attributes["ApproximateNumberOfMessages"], System.Globalization.CultureInfo.InvariantCulture)
            + int.Parse(attributes.Attributes["ApproximateNumberOfMessagesNotVisible"], System.Globalization.CultureInfo.InvariantCulture);
    }
}
