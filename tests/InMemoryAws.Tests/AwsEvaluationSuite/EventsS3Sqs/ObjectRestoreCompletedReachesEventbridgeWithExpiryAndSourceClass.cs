// Translated from behavioral/events__s3__sqs/check_object_restore_completed_reaches_eventbridge_with_expiry_and_source_class.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsS3Sqs;

/// <summary>events__s3__sqs.object-restore-completed-reaches-eventbridge-with-expiry-and-source-class</summary>
[Category("AwsEvaluationSuite")]
public sealed class ObjectRestoreCompletedReachesEventbridgeWithExpiryAndSourceClass
{
    /// <summary>An Expedited restore from S3 Glacier Flexible Retrieval completes in 1-5 minutes.</summary>
    private const double RestoreBudgetS = 240.0;

    /// <summary>
    /// Once HeadObject reports the restored copy, the completion event has max(floor, 3 x the measured
    /// Object Restore Initiated delivery latency) to arrive, capped by the ceiling.
    /// </summary>
    private const double GraceFloorS = 10.0;

    private const double GraceCeilingS = 120.0;
    private const string Key = "archive/ledger.csv";

    /// <summary>
    /// EventBridge/S3 delivery is unordered; a fast Expedited restore can deliver Completed before
    /// Initiated, so the loop waits for both detail-types rather than stopping on the first one seen.
    /// </summary>
    private static readonly string[] WantDetailTypes = ["Object Restore Initiated", "Object Restore Completed"];

    /// <summary>
    /// With EventBridge enabled, a completed restore of a GLACIER object reaches the default bus as
    /// "Object Restore Completed" carrying restore-expiry-time and source-storage-class GLACIER.
    /// </summary>
    [Test]
    [DisplayName("events__s3__sqs.object-restore-completed-reaches-eventbridge-with-expiry-and-source-class")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var sqs = ctx.Sqs;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-s3rc-");
        var url = await S3DefaultBusRoute.Wire(ctx, bucket);
        await S3DefaultBusRoute.EnableEventBridge(ctx, s3, bucket);

        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, ContentBody = "id,total\n1,10\n", StorageClass = S3StorageClass.Glacier });
        var requested = FidelityTime.StartNew();
        await s3.RestoreObjectAsync(new RestoreObjectRequest { BucketName = bucket, Key = Key, Days = 1, RetrievalTier = GlacierJobTier.Expedited });
        var envelopes = new List<System.Text.Json.Nodes.JsonObject>();
        double? initiatedLatencyS = null;
        double? restoredAt = null;
        var graceS = GraceCeilingS;
        var deadline = RestoreBudgetS;
        while (requested.Elapsed.TotalSeconds < deadline)
        {
            envelopes.AddRange((await S3DefaultBusRoute.Receive(sqs, url)).Where(e => S3DefaultBusRoute.ObjectKey(e) == Key));
            var seenTypes = envelopes.Select(S3DefaultBusRoute.DetailType).ToHashSet();
            if (initiatedLatencyS is null && seenTypes.Contains("Object Restore Initiated"))
            {
                initiatedLatencyS = requested.Elapsed.TotalSeconds;
                graceS = Math.Min(Math.Max(GraceFloorS, 3.0 * initiatedLatencyS.Value), GraceCeilingS);
            }

            if (restoredAt is null && ((await S3Fidelity.RestoreHeader(s3, bucket, Key)) ?? "").Contains("ongoing-request=\"false\"", StringComparison.Ordinal))
            {
                restoredAt = requested.Elapsed.TotalSeconds;
            }

            if (restoredAt is not null)
            {
                deadline = Math.Min(deadline, restoredAt.Value + graceS);
            }

            if (WantDetailTypes.All(seenTypes.Contains))
            {
                break;
            }
        }

        var types = envelopes.Select(S3DefaultBusRoute.DetailType).ToList();
        Ensure(types.Contains("Object Restore Initiated"), $"no Object Restore Initiated arrived; saw {Py.Repr(types)}");
        var restore = await S3Fidelity.RestoreHeader(s3, bucket, Key) ?? "";
        var completed = envelopes.Where(e => S3DefaultBusRoute.DetailType(e) == "Object Restore Completed").ToList();
        Ensure(
            completed.Count > 0,
            $"no Object Restore Completed arrived within {graceS:F0}s of the restore completing (3 x the Object Restore Initiated latency of {Py.Repr(initiatedLatencyS)}s, floor {GraceFloorS}s); " +
            $"HeadObject Restore is {Py.Repr(restore)}; detail-types seen {Py.Repr(types)}");
        var detail = completed[0]["detail"]!.AsObject();
        Ensure((string?)detail["source-storage-class"] == "GLACIER", $"source-storage-class in {detail.ToJsonString()}");
        Ensure(!string.IsNullOrEmpty((string?)detail["restore-expiry-time"]), $"restore-expiry-time missing from {detail.ToJsonString()}");
        Ensure(restore.Contains("ongoing-request=\"false\"", StringComparison.Ordinal), $"HeadObject Restore after completion is {Py.Repr(restore)}");
    }
}
