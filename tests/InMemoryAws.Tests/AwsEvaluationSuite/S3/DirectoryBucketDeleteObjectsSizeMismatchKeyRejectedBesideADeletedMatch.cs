// Translated from behavioral/s3/check_directory_bucket_delete_objects_size_mismatch_key_rejected_beside_a_deleted_match.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-delete-objects-size-mismatch-key-rejected-beside-a-deleted-match</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketDeleteObjectsSizeMismatchKeyRejectedBesideADeletedMatch
{
    private const string BatchCode = "412 Precondition Failed";

    private const string Precondition = "At least one of the pre-conditions you specified did not hold";

    private static readonly Dictionary<string, byte[]> Bodies = new(StringComparer.Ordinal)
    {
        ["batch/short.txt"] = "ten bytes!"u8.ToArray(),
        ["batch/longer.txt"] = "exactly twenty bytes"u8.ToArray(),
    };

    /// <summary>
    /// In a directory-bucket DeleteObjects batch the key whose Size condition holds is deleted,
    /// while the key whose Size differs is reported as a 412 error and survives byte for byte.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-delete-objects-size-mismatch-key-rejected-beside-a-deleted-match")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var (bucket, _) = await S3Fidelity.FirstZoneDirectoryBucket(ctx, "sim2real-dbs-", 6);
        const string shortKey = "batch/short.txt";
        const string longer = "batch/longer.txt";
        foreach (var (key, data) in Bodies)
        {
            await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(data) });
        }

        var output = await S3Fidelity.DeleteObjectsAnswer(
            s3,
            bucket,
            new KeyVersion { Key = shortKey, Size = Bodies[shortKey].Length },
            new KeyVersion { Key = longer, Size = Bodies[longer].Length + 5 });
        var deleted = S3Fidelity.DeletedKeys(output);
        Ensure(deleted.SequenceEqual([shortKey]), $"Deleted lists {Py.Repr(deleted)}; only {Py.Repr(shortKey)} met its Size condition");
        var errors = S3Fidelity.DeleteErrors(output);
        Ensure(
            errors.SequenceEqual([(longer, BatchCode, Precondition)]),
            $"Errors for the batch were {Py.Repr(errors.Select(e => new object?[] { e.Key, e.Code, e.Message }).ToList())}");

        var remaining = S3Fidelity.SortedKeys(await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket }));
        Ensure(remaining.SequenceEqual([longer]), $"after the batch the bucket lists {Py.Repr(remaining)}");
        var kept = await S3Fidelity.GetBytes(s3, bucket, longer);
        Ensure(kept.SequenceEqual(Bodies[longer]), $"the refused key now reads {Py.Repr(kept)}");
        var gone = await S3Fidelity.ClientError(() => s3.GetObjectMetadataAsync(bucket, shortKey), "the call was expected to be refused but succeeded");
        Ensure(gone == ("404", "Not Found"), $"the deleted key answered HeadObject with {S3Fidelity.Repr(gone)}");

        var again = await S3Fidelity.DeleteObjectsAnswer(s3, bucket, new KeyVersion { Key = longer, Size = Bodies[longer].Length });
        Ensure(
            (again.DeletedObjects ?? []).Select(d => d.Key).SequenceEqual([longer]),
            $"retrying with the true size gave Deleted={Py.Repr((again.DeletedObjects ?? []).Select(d => d.Key).ToList())}, " +
            $"Errors={Py.Repr(S3Fidelity.DeleteErrors(again).Select(e => e.Code).ToList())}");
        Ensure(
            ((await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket })).S3Objects ?? []).Count == 0,
            "the bucket still lists objects");
    }
}
