// Translated from behavioral/s3/check_get_part_serves_the_latest_upload_of_a_part_while_the_upload_is_open.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.get-part-serves-the-latest-upload-of-a-part-while-the-upload-is-open</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetPartServesTheLatestUploadOfAPartWhileTheUploadIsOpen
{
    private const string Check = "get-part-serves-the-latest-upload-of-a-part-while-the-upload-is-open";

    /// <summary>
    /// GetPart on an open upload reports MultipartUploadStatus IN_PROGRESS and serves the part last
    /// uploaded under its number, with that upload's ETag, also as a 206 byte range; once completed it
    /// reports COMPLETED and serves the same bytes and ETag.
    /// </summary>
    [Test]
    [DisplayName("s3.get-part-serves-the-latest-upload-of-a-part-while-the-upload-is-open")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-gpopen-");
        const string key = "drafts/letter.txt";
        await S3Fidelity.TagBucket(s3, bucket, Check);
        var uploadId = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = key })).UploadId;

        var early = "Dear reader, a rough opening line."u8.ToArray();
        var earlyEtag = await S3Fidelity.UploadPartETag(s3, bucket, key, uploadId, 1, early);
        var (got, body) = await S3Fidelity.GetPart(s3, bucket, key, uploadId, 1);
        Ensure(got.MultipartUploadStatus?.Value == "IN_PROGRESS", $"the open upload reported status {Py.Repr(got.MultipartUploadStatus?.Value)}");
        Ensure(body.SequenceEqual(early), $"the open upload served {Py.Repr(body)}, expected {Py.Repr(early)}");
        Ensure(got.ETag == earlyEtag, "the open upload's part ETag differs from UploadPart's");
        Ensure(got.StorageClass?.Value == "STANDARD", $"storage class {Py.Repr(got.StorageClass?.Value)}");

        var final = "Dear reader, the settled opening, now longer than the first."u8.ToArray();
        var finalEtag = await S3Fidelity.UploadPartETag(s3, bucket, key, uploadId, 1, final);
        Ensure(finalEtag != earlyEtag, "re-uploading different bytes kept the same ETag");
        var (ranged, window) = await S3Fidelity.GetPart(s3, bucket, key, uploadId, 1, "bytes=6-11");
        var status = (int)ranged.HttpStatusCode;
        Ensure(status == 206, $"the ranged read of the open upload answered {status}");
        Ensure(window.SequenceEqual(final[6..12]), $"the range served {Py.Repr(window)}, expected {Py.Repr(final[6..12])}");
        Ensure(
            ranged.ContentRange == $"bytes 6-11/{final.Length}",
            $"ContentRange {Py.Repr(ranged.ContentRange)}, expected bytes 6-11/{final.Length}");
        Ensure(ranged.ETag == finalEtag, "the ranged read's ETag is not the latest upload's");
        Ensure(ranged.MultipartUploadStatus?.Value == "IN_PROGRESS", $"the ranged read reported status {Py.Repr(ranged.MultipartUploadStatus?.Value)}");

        await S3Fidelity.Complete(s3, bucket, key, uploadId, new PartETag(1, finalEtag));
        var (done, doneBody) = await S3Fidelity.GetPart(s3, bucket, key, uploadId, 1);
        Ensure(done.MultipartUploadStatus?.Value == "COMPLETED", $"the completed upload reported status {Py.Repr(done.MultipartUploadStatus?.Value)}");
        Ensure(doneBody.SequenceEqual(final), $"the completed upload served {Py.Repr(doneBody)}, expected {Py.Repr(final)}");
        Ensure(done.ETag == finalEtag, "the completed part's ETag is not the latest upload's");
        Ensure(done.ContentLength == final.Length, $"ContentLength {Py.Repr(done.ContentLength)}");
        var whole = await S3Fidelity.GetBytes(s3, bucket, key);
        Ensure(whole.SequenceEqual(final), $"the object holds {Py.Repr(whole)}, expected the latest part's bytes");
    }
}
