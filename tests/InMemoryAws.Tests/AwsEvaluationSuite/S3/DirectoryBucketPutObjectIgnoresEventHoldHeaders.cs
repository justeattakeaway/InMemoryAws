// Translated from behavioral/s3/check_directory_bucket_put_object_ignores_event_hold_headers.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-put-object-ignores-event-hold-headers</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketPutObjectIgnoresEventHoldHeaders
{
    /// <summary>
    /// A directory bucket stores PutObject uploads naming an event-hold duration in years, with or
    /// without the hold itself, carrying no lock state, so the held object deletes at once.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_PutObject.html
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/s3-express-differences.html
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-put-object-ignores-event-hold-headers")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var zonal = ctx.S3;
        var (bucket, _) = await S3Fidelity.FirstZoneDirectoryBucket(ctx, "sim2real-dbeh");

        (string Key, string? EventHold, byte[] Payload)[] uploads =
        [
            ("ledger/years-only.bin", null, "duration only"u8.ToArray()),
            ("ledger/held.bin", "ON", "hold and duration"u8.ToArray()),
        ];
        foreach (var (key, eventHold, payload) in uploads)
        {
            await S3BucketCompare.Put(zonal, bucket, key, payload, r =>
            {
                r.ObjectLockEventHoldDurationYears = 1;
                if (eventHold is not null)
                {
                    r.ObjectLockEventHold = eventHold;
                }
            });
            var (_, headers) = await S3Fidelity.WithHeaders(zonal, () => zonal.GetObjectMetadataAsync(bucket, key));
            var lockFields = headers.Keys.Where(k => k.StartsWith("x-amz-object-lock", StringComparison.Ordinal)).Order(StringComparer.Ordinal).ToList();
            Ensure(lockFields.Count == 0, $"{Py.Repr(key)} uploaded with ObjectLockEventHold={Py.Repr(eventHold)}, ObjectLockEventHoldDurationYears=1 carries {Py.Repr(lockFields)}");
            var stored = await S3Fidelity.GetBytes(zonal, bucket, key);
            Ensure(stored.SequenceEqual(payload), $"{Py.Repr(key)} reads back {Py.Repr(stored)}, not {Py.Repr(payload)}");
        }

        var keys = S3Fidelity.SortedKeys(await zonal.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket }));
        Ensure(keys.SequenceEqual(uploads.Select(u => u.Key).Order(StringComparer.Ordinal)), $"the directory bucket lists {Py.Repr(keys)}");

        await zonal.DeleteObjectAsync(bucket, "ledger/held.bin");
        var probe = await S3Fidelity.ClientError(() => zonal.GetObjectAsync(bucket, "ledger/held.bin"), "S3 accepted a request it should refuse");
        Ensure(
            probe == ("NoSuchKey", "The specified key does not exist."),
            $"reading the object uploaded with an event hold after its delete answered {S3Fidelity.Repr(probe)}");
        var left = S3Fidelity.SortedKeys(await zonal.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket }));
        Ensure(left.SequenceEqual(["ledger/years-only.bin"]), $"after the delete the bucket lists {Py.Repr(left)}");
    }
}
