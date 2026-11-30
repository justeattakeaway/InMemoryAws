// Translated from behavioral/s3/check_empty_notification_configuration_stops_event_delivery.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.S3;
using Amazon.S3.Model;
using Amazon.SQS;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.empty-notification-configuration-stops-event-delivery</summary>
[Category("AwsEvaluationSuite")]
public sealed class EmptyNotificationConfigurationStopsEventDelivery
{
    private const string Check = "empty-notification-configuration-stops-event-delivery";
    private const double SettleBudgetS = 900.0;

    /// <summary>
    /// Saving an empty NotificationConfiguration stops ObjectCreated events reaching a queue that
    /// received them before, and saving the queue configuration again resumes delivery.
    /// </summary>
    [Test]
    [DisplayName("s3.empty-notification-configuration-stops-event-delivery")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var sqs = ctx.Sqs;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-notifoff-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        var (url, arn) = await S3Fidelity.GrantedEventQueue(
            ctx, "sim2real-notifoff-", $"arn:aws:s3:::{bucket}", "ArnLike", new Dictionary<string, string> { ["sim2real"] = Check });

        QueueConfiguration[] wired = [S3Fidelity.QueueRule("created", arn, ["s3:ObjectCreated:*"])];
        await S3Fidelity.PutQueueRulesOnceValidated(s3, bucket, wired, Math.Max(30.0, Math.Min(120.0, ctx.TimeLeftSeconds - 120.0)));
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "inbox/before.txt", ContentBody = "before" });
        var latency = await AwaitKey(ctx, sqs, url, "inbox/before.txt");

        await s3.PutBucketNotificationAsync(new PutBucketNotificationRequest { BucketName = bucket });
        var cleared = await s3.GetBucketNotificationAsync(new GetBucketNotificationRequest { BucketName = bucket });
        var leftover = new Dictionary<string, object?>();
        if (cleared.QueueConfigurations is { Count: > 0 })
        {
            leftover["QueueConfigurations"] = cleared.QueueConfigurations.Select(c => c.Id).ToList();
        }

        if (cleared.TopicConfigurations is { Count: > 0 })
        {
            leftover["TopicConfigurations"] = cleared.TopicConfigurations.Select(c => c.Id).ToList();
        }

        if (cleared.LambdaFunctionConfigurations is { Count: > 0 })
        {
            leftover["LambdaFunctionConfigurations"] = cleared.LambdaFunctionConfigurations.Select(c => c.Id).ToList();
        }

        if (cleared.EventBridgeConfiguration is not null)
        {
            leftover["EventBridgeConfiguration"] = new Dictionary<string, object?>();
        }

        Ensure(leftover.Count == 0, $"the emptied configuration still reads {Py.Repr(leftover)}");

        // The emptied configuration takes effect eventually: probe until one write goes unannounced.
        var window = Math.Max(10.0, 3.0 * latency);
        await Settle(ctx, s3, sqs, url, bucket, "inbox/off-", window, delivered: false);
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "inbox/while-off.txt", ContentBody = "while-off" });
        var late = await KeysOver(sqs, url, window);
        Ensure(!late.Contains("inbox/while-off.txt"), $"with no configuration in effect the queue still received {Py.Repr(late)}");
        var head = await s3.GetObjectMetadataAsync(bucket, "inbox/while-off.txt");
        Ensure(head.ContentLength == "while-off".Length, $"the unannounced object reads back {head.ContentLength} bytes");

        await S3Fidelity.PutQueueRules(s3, bucket, wired);
        var resumed = await Settle(ctx, s3, sqs, url, bucket, "inbox/on-", window, delivered: true);
        Ensure(!resumed.Contains("inbox/while-off.txt"), $"the object written while notifications were off was announced late: {Py.Repr(resumed)}");
    }

    /// <summary><c>_created_keys(sqs, url)</c>: object keys of the ObjectCreated records in one short receive.</summary>
    private static async Task<List<string>> CreatedKeys(IAmazonSQS sqs, string url) =>
        [.. (await S3Fidelity.ReceiveEventRecords(sqs, url, waitSeconds: 1))
            .Where(r => ((string?)r["eventName"] ?? "").StartsWith("ObjectCreated:", StringComparison.Ordinal))
            .Select(S3Fidelity.RecordKey)];

    /// <summary><c>_await_key(ctx, sqs, url, key)</c>: seconds until an ObjectCreated record for <paramref name="key"/> arrives.</summary>
    private static async Task<double> AwaitKey(FidelityContext ctx, IAmazonSQS sqs, string url, string key)
    {
        var start = FidelityTime.StartNew();
        var budget = Math.Max(30.0, Math.Min(180.0, ctx.TimeLeftSeconds - 60.0));
        var seen = new List<string>();
        while (start.Elapsed.TotalSeconds < budget)
        {
            seen.AddRange(await CreatedKeys(sqs, url));
            if (seen.Contains(key))
            {
                return start.Elapsed.TotalSeconds;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }

        throw Fail($"no ObjectCreated record for {Py.Repr(key)} in {budget:F0}s; saw {Py.Repr(seen)}");
    }

    /// <summary><c>_keys_over(sqs, url, window_s, until)</c>: every ObjectCreated key delivered over the window, or until <paramref name="until"/>.</summary>
    private static async Task<List<string>> KeysOver(IAmazonSQS sqs, string url, double windowS, string? until = null)
    {
        var start = FidelityTime.StartNew();
        var seen = new List<string>();
        while (true)
        {
            seen.AddRange(await CreatedKeys(sqs, url));
            if ((until is not null && seen.Contains(until)) || start.Elapsed.TotalSeconds >= windowS)
            {
                return seen;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }

    /// <summary>
    /// <c>_settle(...)</c>: writes <c>prefix&lt;n&gt;</c> objects, each held a longer window, until one's
    /// delivery matches <paramref name="delivered"/>; returns every key delivered meanwhile.
    /// </summary>
    private static async Task<List<string>> Settle(FidelityContext ctx, IAmazonS3 s3, IAmazonSQS sqs, string url, string bucket, string prefix, double windowS, bool delivered)
    {
        var start = FidelityTime.StartNew();
        var deadline = Math.Min(SettleBudgetS, Math.Max(60.0, ctx.TimeLeftSeconds - 90.0));
        var holdS = windowS;
        var seen = new List<string>();
        for (var n = 0; n < 20; n++)
        {
            if (start.Elapsed.TotalSeconds + holdS > deadline)
            {
                break;
            }

            var key = $"{prefix}{n}.txt";
            await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = key });
            var got = await KeysOver(sqs, url, holdS, until: delivered ? key : null);
            seen.AddRange(got);
            if (got.Contains(key) == delivered)
            {
                return seen;
            }

            holdS = Math.Min(60.0, holdS * 1.5);
        }

        var state = delivered ? "announced" : "unannounced";
        throw Fail($"no write under {Py.Repr(prefix)} was {state} in time; the queue saw {Py.Repr(seen)}");
    }
}
