// Translated from behavioral/s3__sqs/check_object_restore_completed_notification_follows_the_restore_post.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.S3.Model;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3Sqs;

/// <summary>s3__sqs.object-restore-completed-notification-follows-the-restore-post</summary>
[Category("AwsEvaluationSuite")]
public sealed class ObjectRestoreCompletedNotificationFollowsTheRestorePost
{
    /// <summary>An Expedited restore from S3 Glacier Flexible Retrieval completes in 1-5 minutes.</summary>
    private const double RestoreBudgetS = 240.0;

    /// <summary>
    /// Once HeadObject reports the restored copy, the completion notification has max(floor, 3 x the
    /// measured ObjectRestore:Post delivery latency) to arrive, capped by the ceiling.
    /// </summary>
    private const double GraceFloorS = 10.0;
    private const double GraceCeilingS = 120.0;
    private const string Key = "archive/report.csv";

    /// <summary>
    /// A queue subscribed to s3:ObjectRestore:* receives ObjectRestore:Post when the restore is
    /// requested and ObjectRestore:Completed, with its restore expiry, once HeadObject reports the
    /// restored copy.
    /// </summary>
    [Test]
    [DisplayName("s3__sqs.object-restore-completed-notification-follows-the-restore-post")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var sqs = ctx.Sqs;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-rstq-");

        var url = (await sqs.CreateQueueAsync(FidelityContext.UniqueName("sim2real-behav-rstq-"))).QueueUrl;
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
                ["Condition"] = new JsonObject { ["ArnLike"] = new JsonObject { ["aws:SourceArn"] = $"arn:aws:s3:::{bucket}" } },
            }),
        };
        await sqs.SetQueueAttributesAsync(url, new Dictionary<string, string> { ["Policy"] = policy.ToJsonString() });
        await S3Fidelity.PutQueueRules(s3, bucket, [S3Fidelity.QueueRule("restore", arn, ["s3:ObjectRestore:*"])]);
        ctx.OnCleanup(() => s3.PutBucketNotificationAsync(new PutBucketNotificationRequest { BucketName = bucket }));

        await S3Fidelity.PutArchived(s3, bucket, Key, "id,total\n1,10\n"u8.ToArray());
        var requested = FidelityTime.StartNew();
        var status = await S3Fidelity.RestoreStatus(s3, bucket, Key, 1, "Expedited");
        Ensure(status == 202, $"the first RestoreObject was answered {status}, expected 202 Accepted");

        var records = new List<JsonObject>();
        string? restored = null;
        double? postLatencyS = null;
        double? restoredAt = null;
        var graceS = GraceCeilingS;
        var deadline = RestoreBudgetS;
        while (requested.Elapsed.TotalSeconds < deadline)
        {
            foreach (var body in await Receive(sqs, url))
            {
                records.AddRange(((body["Records"] as JsonArray) ?? []).OfType<JsonObject>().Where(r => S3Fidelity.RecordKey(r) == Key));
            }

            var hasPost = records.Any(r => (string?)r["eventName"] == "ObjectRestore:Post");
            var hasCompleted = records.Any(r => (string?)r["eventName"] == "ObjectRestore:Completed");
            if (hasPost && hasCompleted)
            {
                break;
            }

            if (postLatencyS is null && hasPost)
            {
                postLatencyS = requested.Elapsed.TotalSeconds;
                graceS = Math.Min(Math.Max(GraceFloorS, 3.0 * postLatencyS.Value), GraceCeilingS);
            }

            restored = await S3Fidelity.RestoreHeader(s3, bucket, Key);
            if (restoredAt is null && restored is not null && restored.Contains("ongoing-request=\"false\"", StringComparison.Ordinal))
            {
                restoredAt = requested.Elapsed.TotalSeconds;
            }

            if (restoredAt is not null)
            {
                deadline = Math.Min(deadline, restoredAt.Value + graceS);
            }
        }

        var names = records.Select(r => (string?)r["eventName"]).ToList();
        Ensure(names.Contains("ObjectRestore:Post"), $"no ObjectRestore:Post arrived; events seen {Py.Repr(names)}");
        var completed = records.Where(r => (string?)r["eventName"] == "ObjectRestore:Completed").ToList();
        Ensure(
            completed.Count > 0,
            $"no ObjectRestore:Completed arrived within {graceS:F0}s (3 x the ObjectRestore:Post latency of {Py.Repr(postLatencyS)}s, floor {GraceFloorS}s) of HeadObject reporting Restore {Py.Repr(restored)}; events seen {Py.Repr(names)}");
        var data = completed[0]["glacierEventData"]?["restoreEventData"];
        Ensure(
            !string.IsNullOrEmpty((string?)data?["lifecycleRestorationExpiryTime"]),
            $"ObjectRestore:Completed carries no restore expiry: glacierEventData {completed[0]["glacierEventData"]?.ToJsonString()}");
        var head = await S3Fidelity.RestoreHeader(s3, bucket, Key) ?? "";
        Ensure(head.Contains("ongoing-request=\"false\"", StringComparison.Ordinal), $"HeadObject Restore after completion is {Py.Repr(head)}");
    }

    /// <summary><c>_receive(sqs, url)</c>: one 10-second receive, deleting what it read; the parsed bodies.</summary>
    private static async Task<List<JsonObject>> Receive(IAmazonSQS sqs, string url)
    {
        var resp = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 10 });
        var messages = resp.Messages ?? [];
        if (messages.Count > 0)
        {
            await sqs.DeleteMessageBatchAsync(url, [.. messages.Select((m, i) => new DeleteMessageBatchRequestEntry($"d{i}", m.ReceiptHandle))]);
        }

        return [.. messages.Select(m => JsonNode.Parse(m.Body)).OfType<JsonObject>()];
    }
}
