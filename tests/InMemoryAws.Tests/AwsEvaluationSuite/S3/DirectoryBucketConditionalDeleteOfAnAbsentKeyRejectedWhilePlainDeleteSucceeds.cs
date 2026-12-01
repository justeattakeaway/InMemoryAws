// Translated from behavioral/s3/check_directory_bucket_conditional_delete_of_an_absent_key_rejected_while_plain_delete_succeeds.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-conditional-delete-of-an-absent-key-rejected-while-plain-delete-succeeds</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketConditionalDeleteOfAnAbsentKeyRejectedWhilePlainDeleteSucceeds
{
    private const string NoKey = "The specified key does not exist.";

    private static readonly byte[] Body = "kept until all three conditions match"u8.ToArray();

    /// <summary>
    /// In a directory bucket a DeleteObject with a size or modified-time condition on a missing key
    /// is refused NoSuchKey while a plain delete answers 204; all three conditions delete a present
    /// key.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-conditional-delete-of-an-absent-key-rejected-while-plain-delete-succeeds")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var (bucket, _) = await S3Fidelity.FirstZoneDirectoryBucket(ctx, "sim2real-dcm-", 6);
        const string present = "cond/present.txt";
        const string absent = "cond/never-written.txt";

        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = present, InputStream = new MemoryStream(Body) });
        var head = await s3.GetObjectMetadataAsync(bucket, present);

        var plain = (int)(await s3.DeleteObjectAsync(bucket, absent)).HttpStatusCode;
        Ensure(plain == 204, $"an unconditional delete of an absent key answered {plain}");

        foreach (var (condition, names) in new (Action<DeleteObjectRequest>, string)[]
        {
            (r => r.IfMatchSize = head.ContentLength, "['IfMatchSize']"),
            (r => r.IfMatchLastModifiedTime = head.LastModified, "['IfMatchLastModifiedTime']"),
        })
        {
            var request = new DeleteObjectRequest { BucketName = bucket, Key = absent };
            condition(request);
            var got = await S3Fidelity.ClientError(() => s3.DeleteObjectAsync(request), "the call was expected to be refused but succeeded");
            Ensure(got == ("NoSuchKey", NoKey), $"a delete of an absent key conditioned on {names} gave {S3Fidelity.Repr(got)}");
        }

        var missing = await S3Fidelity.ClientError(() => s3.GetObjectMetadataAsync(bucket, absent), "the call was expected to be refused but succeeded");
        Ensure(missing == ("404", "Not Found"), $"the absent key answered HeadObject with {S3Fidelity.Repr(missing)}");
        var listed = S3Fidelity.SortedKeys(await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket }));
        Ensure(listed.SequenceEqual([present]), $"after deletes of an absent key the bucket lists {Py.Repr(listed)}");

        var status = (int)(await s3.DeleteObjectAsync(new DeleteObjectRequest
        {
            BucketName = bucket,
            Key = present,
            IfMatch = head.ETag,
            IfMatchSize = head.ContentLength,
            IfMatchLastModifiedTime = head.LastModified,
        })).HttpStatusCode;
        Ensure(status == 204, $"a delete with all three matching conditions answered {status}");
        var gone = await S3Fidelity.ClientError(() => s3.GetObjectMetadataAsync(bucket, present), "the call was expected to be refused but succeeded");
        Ensure(gone == ("404", "Not Found"), $"after the combined delete, HeadObject answered {S3Fidelity.Repr(gone)}");
        Ensure(
            ((await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket })).S3Objects ?? []).Count == 0,
            "the bucket still lists objects");
    }
}
