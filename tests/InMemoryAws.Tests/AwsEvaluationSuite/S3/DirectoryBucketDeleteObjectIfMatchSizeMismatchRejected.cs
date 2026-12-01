// Translated from behavioral/s3/check_directory_bucket_delete_object_if_match_size_mismatch_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-delete-object-if-match-size-mismatch-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketDeleteObjectIfMatchSizeMismatchRejected
{
    private const string Precondition = "At least one of the pre-conditions you specified did not hold";

    private static readonly byte[] Body = "payload-of-exactly-31-bytes-ok!"u8.ToArray();

    /// <summary>
    /// A directory-bucket DeleteObject whose x-amz-if-match-size differs from the object's size is
    /// refused with 412 PreconditionFailed and leaves the bytes readable; the true size deletes it.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-delete-object-if-match-size-mismatch-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var (bucket, _) = await S3Fidelity.FirstZoneDirectoryBucket(ctx, "sim2real-dsz-", 6);
        const string key = "sized/item.bin";

        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(Body) });
        var size = (await s3.GetObjectMetadataAsync(bucket, key)).ContentLength;
        Ensure(size == Body.Length, $"stored size is {size}, wrote {Body.Length} bytes");

        var got = await S3Fidelity.ClientError(
            () => s3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = key, IfMatchSize = size + 1 }),
            "the call was expected to be refused but succeeded");
        Ensure(got == ("PreconditionFailed", Precondition), $"a delete conditioned on size {size + 1} for a {size}-byte object gave {S3Fidelity.Repr(got)}");

        var survivor = await S3Fidelity.GetBytes(s3, bucket, key);
        Ensure(survivor.SequenceEqual(Body), $"after the refused delete the object reads {Py.Repr(survivor)}");

        got = await S3Fidelity.ClientError(
            () => s3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = key, IfMatchSize = size - 1 }),
            "the call was expected to be refused but succeeded");
        Ensure(got == ("PreconditionFailed", Precondition), $"a delete conditioned on the smaller size {size - 1} gave {S3Fidelity.Repr(got)}");

        var status = (int)(await s3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = key, IfMatchSize = size })).HttpStatusCode;
        Ensure(status == 204, $"a delete conditioned on the true size {size} answered {status}");

        var gone = await S3Fidelity.ClientError(() => s3.GetObjectMetadataAsync(bucket, key), "the call was expected to be refused but succeeded");
        Ensure(gone == ("404", "Not Found"), $"after the matching delete, HeadObject answered {S3Fidelity.Repr(gone)}");
        var listed = await S3CoreFidelity.ListAllKeys(s3, bucket);
        Ensure(!listed.Contains(key), $"the deleted key is still listed: {Py.Repr(listed)}");
    }
}
