// Translated from behavioral/events__s3__sqs/check_put_object_retention_reaches_eventbridge_as_object_retention_updated.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsS3Sqs;

/// <summary>events__s3__sqs.put-object-retention-reaches-eventbridge-as-object-retention-updated</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutObjectRetentionReachesEventbridgeAsObjectRetentionUpdated
{
    private const double DeliveryBudgetS = 300.0;
    private const double WarmupBudgetS = 120.0;
    private const string Key = "records/contract.pdf";

    /// <summary>
    /// PutObjectRetention on an Object Lock bucket reaches EventBridge as "Object Retention
    /// Updated" whose object-retention-event-data names the new mode, after the object's own
    /// "Object Created".
    /// </summary>
    [Test]
    [DisplayName("events__s3__sqs.put-object-retention-reaches-eventbridge-as-object-retention-updated")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var sqs = ctx.Sqs;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-s3ret-", objectLockEnabled: true);
        var url = await S3DefaultBusRoute.Wire(ctx, bucket);
        await S3DefaultBusRoute.EnableEventBridge(ctx, s3, bucket);
        await S3DefaultBusRoute.ProveRouteLive(s3, sqs, url, bucket, WarmupBudgetS);

        var version = (await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, ContentBody = "signed" })).VersionId;
        var now = FidelityTime.UtcNow.UtcDateTime.AddDays(1);
        var until = new DateTime(now.Ticks - (now.Ticks % TimeSpan.TicksPerSecond), DateTimeKind.Utc);
        await s3.PutObjectRetentionAsync(new PutObjectRetentionRequest
        {
            BucketName = bucket,
            Key = Key,
            VersionId = version,
            Retention = new ObjectLockRetention { Mode = ObjectLockRetentionMode.Governance, RetainUntilDate = until },
        });
        var got = (await s3.GetObjectRetentionAsync(new GetObjectRetentionRequest { BucketName = bucket, Key = Key, VersionId = version })).Retention;
        Ensure(got.Mode?.Value == "GOVERNANCE", $"GetObjectRetention read back mode {Py.Repr(got.Mode?.Value)}");

        var budgetS = BudgetS(ctx, DeliveryBudgetS);
        var envelopes = await S3DefaultBusRoute.CollectUntil(
            sqs, url, Key,
            seen => seen.Any(e => S3DefaultBusRoute.DetailType(e) == "Object Created") && seen.Any(e => S3DefaultBusRoute.DetailType(e) == "Object Retention Updated"),
            budgetS,
            boundWait: true);
        var types = envelopes.Select(S3DefaultBusRoute.DetailType).ToList();
        Ensure(types.Contains("Object Created"), $"no Object Created arrived for the locked object; saw {Py.Repr(types)}");
        var updated = envelopes.Where(e => S3DefaultBusRoute.DetailType(e) == "Object Retention Updated").ToList();
        Ensure(updated.Count > 0, $"no Object Retention Updated arrived within {budgetS:F0}s; saw {Py.Repr(types)}");
        var data = updated[0]["detail"]?["object-retention-event-data"];
        Ensure((string?)data?["mode"] == "GOVERNANCE", $"object-retention-event-data was {data?.ToJsonString() ?? "{}"}");
        var named = (string?)updated[0]["detail"]!["object"]!["version-id"];
        Ensure(named == version, $"the event names version {Py.Repr(named)}, expected {Py.Repr(version)}");
    }

    /// <summary><c>_budget_s(ctx, cap_s)</c>: the cap, bounded by the runner's remaining time less 5 s.</summary>
    private static double BudgetS(FidelityContext ctx, double capS) => Math.Max(1.0, Math.Min(capS, ctx.TimeLeftSeconds - 5.0));
}
