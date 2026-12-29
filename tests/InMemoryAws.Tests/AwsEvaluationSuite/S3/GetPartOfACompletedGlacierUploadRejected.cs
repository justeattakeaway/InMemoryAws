// Translated from behavioral/s3/check_get_part_of_a_completed_glacier_upload_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.get-part-of-a-completed-glacier-upload-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetPartOfACompletedGlacierUploadRejected
{
    private const string Check = "get-part-of-a-completed-glacier-upload-rejected";
    private static readonly (string? Code, string? Message) Archived = ("InvalidObjectState", "The operation is not valid for the object's storage class");

    /// <summary><c>_one_part_upload</c>: opens an upload of <paramref name="key"/> in <paramref name="storageClass"/> holding <paramref name="body"/> as part 1.</summary>
    private static async Task<(string UploadId, string ETag)> OnePartUpload(
        FidelityContext ctx, IAmazonS3 s3, string bucket, string key, byte[] body, S3StorageClass storageClass)
    {
        var uploadId = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = key, StorageClass = storageClass })).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortUnlessGone(s3, bucket, key, uploadId));

        // The upload id is an opaque token sent back in the query string: non-empty, no whitespace.
        Ensure(
            !string.IsNullOrEmpty(uploadId) && !uploadId.Any(char.IsWhiteSpace),
            $"CreateMultipartUpload returned an upload id that is not a token: {Py.Repr(uploadId)}");
        var etag = await S3Fidelity.UploadPartETag(s3, bucket, key, uploadId, 1, body);

        // A part stored with SSE-S3 carries the quoted hex MD5 of its bytes as its ETag.
        Ensure(etag == S3Fidelity.Md5ETag(body), $"UploadPart returned ETag {Py.Repr(etag)}, not the quoted MD5 of the part's bytes");
        return (uploadId, etag);
    }

    /// <summary>
    /// GetPart serves a GLACIER upload's part while the upload is open, and answers
    /// InvalidObjectState once it completes into an archived object; a STANDARD twin still serves.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_GetPart.html
    /// </summary>
    [Test]
    [DisplayName("s3.get-part-of-a-completed-glacier-upload-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-gparch-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        const string coldKey = "ledger/archived-batch.bin";
        const string warmKey = "ledger/standard-batch.bin";
        var coldBody = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("cold ledger rows ", 8)));
        var warmBody = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("warm ledger rows ", 8)));

        var (coldId, coldETag) = await OnePartUpload(ctx, s3, bucket, coldKey, coldBody, S3StorageClass.Glacier);
        var (warmId, warmETag) = await OnePartUpload(ctx, s3, bucket, warmKey, warmBody, S3StorageClass.Standard);
        Ensure(coldId != warmId, "two open uploads were given the same upload id");

        var (openRead, openBytes) = await S3Fidelity.GetPart(s3, bucket, coldKey, coldId, 1);
        Ensure(openBytes.SequenceEqual(coldBody), $"the open GLACIER upload's part read back {Py.Repr(openBytes)}");
        Ensure(openRead.StorageClass?.Value == "GLACIER", $"the open upload's part reported storage class {Py.Repr(openRead.StorageClass?.Value)}");

        foreach (var (key, uploadId, etag) in new[] { (coldKey, coldId, coldETag), (warmKey, warmId, warmETag) })
        {
            await S3Fidelity.Complete(s3, bucket, key, uploadId, S3Fidelity.Part(1, etag));
        }

        var storedClass = (await s3.GetObjectMetadataAsync(bucket, coldKey)).StorageClass?.Value;
        Ensure(storedClass == "GLACIER", $"the completed object is stored as {Py.Repr(storedClass)}");

        var got = await S3Fidelity.ClientError(
            () => S3Fidelity.GetPart(s3, bucket, coldKey, coldId, 1), "the call was expected to be refused but returned a part");
        Ensure(got == Archived, $"GetPart of the completed GLACIER upload answered {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(Archived)}");

        var (warmRead, warmBytes) = await S3Fidelity.GetPart(s3, bucket, warmKey, warmId, 1);
        Ensure(warmBytes.SequenceEqual(warmBody), $"the completed STANDARD twin's part read back {Py.Repr(warmBytes)}");
        var status = warmRead.MultipartUploadStatus?.Value;
        Ensure(status == "COMPLETED", $"the STANDARD twin's part reported upload status {Py.Repr(status)}");
    }
}
