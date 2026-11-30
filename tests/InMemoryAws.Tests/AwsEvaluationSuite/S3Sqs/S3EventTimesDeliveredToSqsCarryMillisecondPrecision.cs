// Translated from behavioral/s3__sqs/check_s3_event_times_delivered_to_sqs_carry_millisecond_precision.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.S3.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3Sqs;

/// <summary>s3__sqs.s3-event-times-delivered-to-sqs-carry-millisecond-precision</summary>
[Category("AwsEvaluationSuite")]
public sealed partial class S3EventTimesDeliveredToSqsCarryMillisecondPrecision
{
    private const string Check = "s3-event-times-delivered-to-sqs-carry-millisecond-precision";

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}\.\d{3}Z$")]
    private static partial Regex Millis();

    /// <summary>
    /// An ObjectCreated record that S3 delivers to an SQS queue carries an eventTime that is ISO-8601
    /// with exactly three fractional digits, as in 1970-01-01T00:00:00.000Z.
    /// </summary>
    [Test]
    [DisplayName("s3__sqs.s3-event-times-delivered-to-sqs-carry-millisecond-precision")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var s3 = ctx.S3;
        var bucket = FidelityContext.UniqueName("sim2real-evt-");
        await S3NotificationRuleChecks.CreateNamedBucket(ctx, bucket, check: null);
        var (url, arn) = await S3NotificationRuleChecks.CheckQueue(ctx, "sim2real-evt-", Check);
        await S3NotificationRuleChecks.AllowService(sqs, url, arn, "s3.amazonaws.com", $"arn:aws:s3:::{bucket}");
        await s3.PutBucketNotificationAsync(new PutBucketNotificationRequest
        {
            BucketName = bucket,
            QueueConfigurations = [new QueueConfiguration { Queue = arn, Events = ["s3:ObjectCreated:*"] }],
        });
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "obj.txt", ContentBody = "payload" });

        var bodies = new List<JsonObject>();
        var started = FidelityTime.StartNew();
        var deadline = Math.Max(1.0, Math.Min(60, ctx.TimeLeftSeconds - 5.0));
        while (started.Elapsed.TotalSeconds < deadline && !bodies.Exists(b => b.ContainsKey("Records")))
        {
            bodies.AddRange(await Drain(ctx, url, windowSeconds: 3));
        }

        var records = bodies.SelectMany(b => b["Records"] is JsonArray found ? found.OfType<JsonObject>() : []).ToList();
        Ensure(records.Count > 0, $"expected an ObjectCreated record, the queue held {Py.Repr(bodies.Select(b => b.ToJsonString()).ToList())}");
        var eventTime = (string?)records[0]["eventTime"];
        Ensure(
            eventTime is not null && Millis().IsMatch(eventTime),
            $"eventTime is {Py.Repr(eventTime)}; expected millisecond precision like 1970-01-01T00:00:00.000Z");
    }

    /// <summary><c>_drain</c>: every message received within <paramref name="windowSeconds"/> seconds, each one deleted.</summary>
    private static async Task<List<JsonObject>> Drain(FidelityContext ctx, string url, double windowSeconds)
    {
        var got = new List<JsonObject>();
        var started = FidelityTime.StartNew();
        while (started.Elapsed.TotalSeconds < windowSeconds)
        {
            var received = await ctx.Sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2 });
            foreach (var message in received.Messages ?? [])
            {
                got.Add(JsonNode.Parse(message.Body)!.AsObject());
                await ctx.Sqs.DeleteMessageAsync(url, message.ReceiptHandle);
            }
        }

        return got;
    }
}
