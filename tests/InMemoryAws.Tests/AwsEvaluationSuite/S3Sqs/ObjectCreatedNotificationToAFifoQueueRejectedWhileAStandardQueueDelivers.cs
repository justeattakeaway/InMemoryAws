// Translated from behavioral/s3__sqs/check_object_created_notification_to_a_fifo_queue_rejected_while_a_standard_queue_delivers.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.S3.Model;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3Sqs;

/// <summary>s3__sqs.object-created-notification-to-a-fifo-queue-rejected-while-a-standard-queue-delivers</summary>
[Category("AwsEvaluationSuite")]
public sealed class ObjectCreatedNotificationToAFifoQueueRejectedWhileAStandardQueueDelivers
{
    private const string Check = "object-created-notification-to-a-fifo-queue-rejected-while-a-standard-queue-delivers";

    /// <summary>
    /// S3 refuses a queue notification whose destination is a FIFO queue and keeps the existing
    /// configuration, while the same configuration naming a standard queue is accepted and delivers.
    /// </summary>
    [Test]
    [DisplayName("s3__sqs.object-created-notification-to-a-fifo-queue-rejected-while-a-standard-queue-delivers")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var sqs = ctx.Sqs;

        var bucket = FidelityContext.UniqueName("sim2real-xsvc-fifo-dest-").ToLowerInvariant();
        bucket = bucket[..Math.Min(63, bucket.Length)];
        await S3NotificationRuleChecks.CreateNamedBucket(ctx, bucket, Check);
        var bucketArn = $"arn:aws:s3:::{bucket}";

        var (stdUrl, stdArn) = await QueueForBucket(ctx, sqs, FidelityContext.UniqueName("sim2real-xsvc-std-"), bucketArn, fifo: false);
        var (_, fifoArn) = await QueueForBucket(ctx, sqs, FidelityContext.UniqueName("sim2real-xsvc-fifo-") + ".fifo", bucketArn, fifo: true);

        static QueueConfiguration Config(string queueArn) => S3Fidelity.QueueRule("created", queueArn, ["s3:ObjectCreated:*"]);

        await S3Fidelity.PutQueueRules(s3, bucket, [Config(stdArn)]);
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "before/one.txt", ContentBody = "one" });
        var keys = await ObjectKeysDelivered(sqs, stdUrl, 90);
        Ensure(keys.SequenceEqual(["before/one.txt"]), $"the standard queue received keys {Py.Repr(keys)}");

        var got = await S3Fidelity.ErrorPair(
            () => S3Fidelity.PutQueueRules(s3, bucket, [Config(fifoArn)]),
            "the call was accepted, expected a refusal");
        Ensure(
            got == ("InvalidArgument", "FIFO SQS queues are not supported."),
            $"a FIFO queue destination was answered with {S3Fidelity.Repr(got)}");

        var live = await S3Fidelity.StoredQueueRules(s3, bucket);
        Ensure(
            live.Select(c => (c.Id, c.Queue)).SequenceEqual([("created", stdArn)]),
            $"after the refused FIFO configuration the bucket holds {live.Count} queue configuration(s), expected only the standard queue's");

        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "after/two.txt", ContentBody = "two" });
        keys = await ObjectKeysDelivered(sqs, stdUrl, 90);
        Ensure(keys.SequenceEqual(["after/two.txt"]), $"after the refusal the standard queue received {Py.Repr(keys)}");
    }

    /// <summary><c>_queue_for_bucket</c>: a queue whose policy lets S3 deliver from <paramref name="bucketArn"/> only.</summary>
    private static async Task<(string Url, string Arn)> QueueForBucket(FidelityContext ctx, IAmazonSQS sqs, string name, string bucketArn, bool fifo)
    {
        var attributes = fifo ? new Dictionary<string, string> { ["FifoQueue"] = "true", ["ContentBasedDeduplication"] = "true" } : [];
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = name, Attributes = attributes, Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(() => S3Fidelity.NotificationDeleteQueue(sqs, url));
        var arn = await S3Fidelity.NotificationQueueArn(sqs, url);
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
                    ["ArnEquals"] = new JsonObject { ["aws:SourceArn"] = bucketArn },
                    ["StringEquals"] = new JsonObject { ["aws:SourceAccount"] = ctx.Account },
                },
            }),
        };
        await sqs.SetQueueAttributesAsync(url, new Dictionary<string, string> { ["Policy"] = policy.ToJsonString() });
        return (url, arn);
    }

    /// <summary><c>_object_keys_delivered</c>: receives until an ObjectCreated record arrives or the budget runs out; returns its keys.</summary>
    private static async Task<List<string>> ObjectKeysDelivered(IAmazonSQS sqs, string url, double budgetSeconds)
    {
        var started = FidelityTime.StartNew();
        while (started.Elapsed.TotalSeconds < budgetSeconds)
        {
            var received = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 5 });
            var keys = new List<string>();
            foreach (var message in received.Messages ?? [])
            {
                await sqs.DeleteMessageAsync(url, message.ReceiptHandle);
                if (JsonNode.Parse(message.Body) is JsonObject body && body["Records"] is JsonArray records)
                {
                    keys.AddRange(records.OfType<JsonObject>()
                        .Where(r => ((string?)r["eventName"] ?? string.Empty).StartsWith("ObjectCreated:", StringComparison.Ordinal))
                        .Select(S3Fidelity.RecordKey));
                }
            }

            if (keys.Count > 0)
            {
                return keys;
            }
        }

        throw Fail($"no ObjectCreated record reached the standard queue in {budgetSeconds}s");
    }
}
