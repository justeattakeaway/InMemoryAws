// Translated from behavioral/s3/check_copy_of_an_archived_noncurrent_version_rejected_while_the_current_version_copies.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.copy-of-an-archived-noncurrent-version-rejected-while-the-current-version-copies</summary>
[Category("AwsEvaluationSuite")]
public sealed class CopyOfAnArchivedNoncurrentVersionRejectedWhileTheCurrentVersionCopies
{
    private const string Check = "copy-of-an-archived-noncurrent-version-rejected-while-the-current-version-copies";

    private static async Task<int> HeadStatus(IAmazonS3 s3, string bucket, string key) =>
        await FidelityContext.CaptureError(() => s3.GetObjectMetadataAsync(bucket, key)) is { } error ? (int)error.StatusCode : 200;

    /// <summary>
    /// CopyObject naming a noncurrent GLACIER version is refused with InvalidObjectState and writes
    /// nothing, while copying the same key's current STANDARD version succeeds with its bytes.
    /// </summary>
    [Test]
    [DisplayName("s3.copy-of-an-archived-noncurrent-version-rejected-while-the-current-version-copies")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-cpyver-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        await S3Fidelity.EnableVersioning(s3, bucket);

        const string key = "docs/contract.txt";
        var archivedV = (await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = key,
            ContentBody = "draft kept in the archive",
            StorageClass = S3StorageClass.Glacier,
        })).VersionId;
        var currentBody = "signed copy kept in standard"u8.ToArray();
        var currentV = (await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(currentBody) })).VersionId;

        const string frozenDest = "copies/from-archived-version.txt";
        var got = await S3Fidelity.ErrorPair(
            () => s3.CopyObjectAsync(new CopyObjectRequest { SourceBucket = bucket, SourceKey = key, SourceVersionId = archivedV, DestinationBucket = bucket, DestinationKey = frozenDest }),
            "the call succeeded where a refusal was expected");
        Ensure(
            got == ("InvalidObjectState", "Operation is not valid for the source object's storage class"),
            $"copying the archived noncurrent version answered {S3Fidelity.Repr(got)}");
        var status = await HeadStatus(s3, bucket, frozenDest);
        Ensure(status == 404, $"the refused copy's destination answers HeadObject with {status}");

        const string liveDest = "copies/from-current-version.txt";
        var output = await s3.CopyObjectAsync(new CopyObjectRequest { SourceBucket = bucket, SourceKey = key, SourceVersionId = currentV, DestinationBucket = bucket, DestinationKey = liveDest });
        Ensure(output.SourceVersionId == currentV, "CopyObject did not report the named source version back as CopySourceVersionId");
        var body = await S3Fidelity.GetBytes(s3, bucket, liveDest);
        Ensure(body.SequenceEqual(currentBody), $"the copy of the current version reads {Py.Repr(body)}");
        var archivedHead = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = key, VersionId = archivedV });
        Ensure(archivedHead.StorageClass?.Value == "GLACIER", $"the archived version now reads StorageClass={Py.Repr(archivedHead.StorageClass?.Value)}");
    }
}
