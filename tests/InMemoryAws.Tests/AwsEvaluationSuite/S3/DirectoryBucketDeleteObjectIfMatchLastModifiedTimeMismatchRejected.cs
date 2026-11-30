// Translated from behavioral/s3/check_directory_bucket_delete_object_if_match_last_modified_time_mismatch_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-delete-object-if-match-last-modified-time-mismatch-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketDeleteObjectIfMatchLastModifiedTimeMismatchRejected
{
    private const string Precondition = "At least one of the pre-conditions you specified did not hold";

    private static readonly byte[] Body = "timestamped object body"u8.ToArray();

    /// <summary>
    /// A directory-bucket DeleteObject whose x-amz-if-match-last-modified-time is not the object's
    /// LastModified is refused with 412 and the object stays; its own LastModified deletes it.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-delete-object-if-match-last-modified-time-mismatch-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var (bucket, _) = await S3Fidelity.FirstZoneDirectoryBucket(ctx, "sim2real-dlm-", 6);
        const string key = "stamped/item.txt";

        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(Body) });
        var stamp = (await s3.GetObjectMetadataAsync(bucket, key)).LastModified!.Value;

        foreach (var (shift, shown) in new[] { (TimeSpan.FromHours(-1), "-1 day, 23:00:00"), (TimeSpan.FromSeconds(1), "0:00:01") })
        {
            var wrong = stamp + shift;
            var got = await S3Fidelity.ClientError(
                () => s3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = key, IfMatchLastModifiedTime = wrong }),
                "the call was expected to be refused but succeeded");
            Ensure(got == ("PreconditionFailed", Precondition), $"a delete conditioned on LastModified shifted by {shown} gave {S3Fidelity.Repr(got)}");
        }

        using (var still = await s3.GetObjectAsync(bucket, key))
        {
            Ensure((await S3Fidelity.ReadBody(still)).SequenceEqual(Body), "the refused deletes changed the object's bytes");
            Ensure(still.LastModified == stamp, $"LastModified moved from {stamp:o} to {still.LastModified:o} after refused deletes");
        }

        var status = (int)(await s3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = key, IfMatchLastModifiedTime = stamp })).HttpStatusCode;
        Ensure(status == 204, $"a delete conditioned on the object's own LastModified answered {status}");

        var gone = await S3Fidelity.ClientError(() => s3.GetObjectMetadataAsync(bucket, key), "the call was expected to be refused but succeeded");
        Ensure(gone == ("404", "Not Found"), $"after the matching delete, HeadObject answered {S3Fidelity.Repr(gone)}");
    }
}
