// Translated from behavioral/s3__sqs/check_queue_notification_with_no_event_types_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.S3.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3Sqs;

/// <summary>s3__sqs.queue-notification-with-no-event-types-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class QueueNotificationWithNoEventTypesRejected
{
    private const string Check = "queue-notification-with-no-event-types-rejected";
    private const string Key = "inbound/order-1187.json";

    /// <summary>
    /// A queue notification naming no event type is refused and leaves the bucket's working queue
    /// configuration in place, which still delivers the configured event.
    /// </summary>
    [Test]
    [DisplayName("s3__sqs.queue-notification-with-no-event-types-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var sqs = ctx.Sqs;
        var bucket = FidelityContext.UniqueName("sim2real-qne-");
        var (url, queueArn) = await S3Fidelity.GrantedEventQueue(
            ctx, "sim2real-qne-", $"arn:aws:s3:::{bucket}", "ArnLike", new Dictionary<string, string> { ["sim2real"] = Check });

        await S3NotificationRuleChecks.CreateNamedBucket(ctx, bucket, Check);

        var working = S3Fidelity.QueueRule("orders-created", queueArn, ["s3:ObjectCreated:Put"]);
        await S3Fidelity.PutQueueRules(s3, bucket, [working]);

        var refused = await S3Fidelity.ErrorPair(
            () => S3Fidelity.PutQueueRules(s3, bucket, [working, new QueueConfiguration { Id = "orders-unscoped", Queue = queueArn, Events = [] }]),
            "the request was expected to be refused but was accepted");
        Ensure(
            refused == ("MalformedXML", "The XML you provided was not well-formed or did not validate against our published schema"),
            $"a queue configuration with no event types answered {S3Fidelity.Repr(refused)}");

        var kept = await S3Fidelity.StoredQueueRules(s3, bucket);
        var shape = kept.Select(c => (object?)new object?[] { c.Id, c.Queue, c.Events.Select(e => (string)e).ToArray() }).ToList();
        Ensure(
            Py.Equal(shape, new List<object?> { new object?[] { "orders-created", queueArn, new[] { "s3:ObjectCreated:Put" } } }),
            $"after the refusal the queue configurations read {Py.Repr(shape)}");

        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, ContentBody = "{\"order\": 1187}" });
        var delivered = await KeysDelivered(ctx, url);
        Ensure(delivered.Contains(Key), $"delivered keys were {Py.Repr(delivered.Order(StringComparer.Ordinal).ToList())}");
    }

    /// <summary>Object keys named by ObjectCreated records on the queue, polled until <see cref="Key"/> shows.</summary>
    private static async Task<HashSet<string>> KeysDelivered(FidelityContext ctx, string url)
    {
        var left = ctx.TimeLeftSeconds;
        var deadline = Math.Max(20.0, Math.Min(120.0, left / 3));
        var started = FidelityTime.StartNew();
        var keys = new HashSet<string>(StringComparer.Ordinal);
        while (!keys.Contains(Key))
        {
            var received = await ctx.Sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 5 });
            foreach (var message in received.Messages ?? [])
            {
                if (JsonNode.Parse(message.Body) is JsonObject body && body["Records"] is JsonArray records)
                {
                    foreach (var record in records.OfType<JsonObject>())
                    {
                        if (((string?)record["eventName"] ?? string.Empty).StartsWith("ObjectCreated:", StringComparison.Ordinal))
                        {
                            keys.Add(S3Fidelity.RecordKey(record));
                        }
                    }
                }
            }

            if (!keys.Contains(Key) && started.Elapsed.TotalSeconds > deadline)
            {
                throw Fail($"no ObjectCreated record for {Py.Repr(Key)} arrived; saw keys {Py.Repr(keys.Order(StringComparer.Ordinal).ToList())}");
            }
        }

        return keys;
    }
}
