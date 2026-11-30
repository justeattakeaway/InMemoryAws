// Translated from behavioral/events__s3__sqs/check_object_restore_initiated_names_the_source_storage_class.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsS3Sqs;

/// <summary>events__s3__sqs.object-restore-initiated-names-the-source-storage-class</summary>
[Category("AwsEvaluationSuite")]
public sealed class ObjectRestoreInitiatedNamesTheSourceStorageClass
{
    private const double DeliveryBudgetS = 300.0;
    private const double WarmupBudgetS = 120.0;
    private const string Key = "archive/data.csv";
    private const string RestoreInitiated = "Object Restore Initiated";

    /// <summary>
    /// An "Object Restore Initiated" event for a GLACIER object names the storage class being
    /// restored from in detail.source-storage-class.
    /// </summary>
    [Test]
    [DisplayName("events__s3__sqs.object-restore-initiated-names-the-source-storage-class")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var sqs = ctx.Sqs;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-s3ri-");
        var url = await S3DefaultBusRoute.Wire(ctx, bucket);
        await S3DefaultBusRoute.EnableEventBridge(ctx, s3, bucket);
        await S3DefaultBusRoute.ProveRouteLive(s3, sqs, url, bucket, WarmupBudgetS);

        const string key = $"glacier/{Key}";
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "id\n1\n", StorageClass = S3StorageClass.Glacier });
        await s3.RestoreObjectAsync(new RestoreObjectRequest { BucketName = bucket, Key = key, Days = 1, RetrievalTier = GlacierJobTier.Expedited });

        // EventBridge does not guarantee delivery order, and an Expedited restore can finish fast
        // enough that "Completed" is delivered before "Initiated"; keep receiving past any earlier
        // "Completed" and stop as soon as this restore's "Initiated" has turned up.
        var envelopes = await S3DefaultBusRoute.CollectUntil(
            sqs, url, key, got => got.Any(e => S3DefaultBusRoute.DetailType(e) == RestoreInitiated), DeliveryBudgetS);
        var initiated = envelopes.Where(e => S3DefaultBusRoute.DetailType(e) == RestoreInitiated).ToList();
        Ensure(
            initiated.Count > 0,
            $"no {Py.Repr(RestoreInitiated)} for the GLACIER object within {DeliveryBudgetS}s; saw {Py.Repr(envelopes.Select(S3DefaultBusRoute.DetailType).ToList())}");
        var source = (string?)initiated[0]["detail"]!["source-storage-class"];
        Ensure(source == "GLACIER", $"source-storage-class was {Py.Repr(source)}");
    }
}
