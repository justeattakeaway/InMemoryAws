// Translated from behavioral/s3/check_complete_composite_crc32c_upload_citing_a_wrong_part_digest_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.complete-composite-crc32c-upload-citing-a-wrong-part-digest-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CompleteCompositeCrc32cUploadCitingAWrongPartDigestRejected
{
    private const string Check = "complete-composite-crc32c-upload-citing-a-wrong-part-digest-rejected";
    private const string InvalidPart =
        "One or more of the specified parts could not be found.  The part may not have been uploaded, " +
        "or the specified entity tag may not match the part's entity tag.";

    /// <summary>
    /// CompleteMultipartUpload on a COMPOSITE CRC32C upload that cites a CRC-32C other than the
    /// stored part's is refused with InvalidPart and creates no object; the stored digest completes it.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_CompleteMultipartUpload.html
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/checking-object-integrity-upload.html
    /// </summary>
    [Test]
    [DisplayName("s3.complete-composite-crc32c-upload-citing-a-wrong-part-digest-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-c32cdone-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        const string key = "uploads/only-part.txt";
        var body = S3Fidelity.RepeatText("composite crc32c single part payload\n", 40);
        byte[] decoy = [.. body[..^1], (byte)'?'];
        var (right, wrong) = (S3Fidelity.Crc32CB64(body), S3Fidelity.Crc32CB64(decoy));
        Ensure(right != wrong, "the altered bytes share the part's CRC-32C; choose another change");

        var uploadId = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest
        {
            BucketName = bucket,
            Key = key,
            ChecksumAlgorithm = ChecksumAlgorithm.CRC32C,
            ChecksumType = ChecksumType.COMPOSITE,
        })).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortUnlessGone(s3, bucket, key, uploadId));
        Ensure(uploadId?.Length is >= 1 and <= 2048, $"CreateMultipartUpload answered UploadId={Py.Repr(uploadId)}, want a non-empty opaque token");
        var part = await s3.UploadPartAsync(new UploadPartRequest
        {
            BucketName = bucket,
            Key = key,
            UploadId = uploadId,
            PartNumber = 1,
            InputStream = new MemoryStream(body),
            ChecksumCRC32C = right,
        });
        Ensure(part.ChecksumCRC32C == right, $"UploadPart answered ChecksumCRC32C={Py.Repr(part.ChecksumCRC32C)}, want {Py.Repr(right)}");

        var (code, message, status) = await S3Fidelity.RefusalWithStatus(
            () => S3Fidelity.Complete(s3, bucket, key, uploadId!, new PartETag { PartNumber = 1, ETag = part.ETag, ChecksumCRC32C = wrong }),
            "the call was expected to be refused but answered a response");
        Ensure(
            (code, message) == ("InvalidPart", InvalidPart),
            $"completing with another CRC-32C for part 1 answered {S3Fidelity.Repr((code, message))}");
        Ensure(status == 400, $"the InvalidPart refusal answered HTTP {status}, want 400");

        var absent = await S3Fidelity.HeadError(s3, bucket, key, "the call was expected to be refused but answered a response");
        Ensure(absent.Code == "404", $"after the refused completion HeadObject answered {S3Fidelity.Repr(absent)}, want ('404', 404)");
        var listed = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, Prefix = key });
        Ensure(
            listed.KeyCount == 0,
            $"after the refused completion ListObjectsV2 listed {Py.Repr(S3Listing.Keys(listed))}, want no key");
        var still = await s3.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = key, UploadId = uploadId });
        var kept = (still.Parts ?? []).Select(p => (p.PartNumber, p.ChecksumCRC32C)).ToList();
        Ensure(kept.SequenceEqual([(1, right)]), $"the upload kept parts {Py.Repr(kept)} after the refusal, want [(1, {Py.Repr(right)})]");

        var done = await S3Fidelity.Complete(s3, bucket, key, uploadId!, new PartETag { PartNumber = 1, ETag = part.ETag, ChecksumCRC32C = right });
        Ensure(
            done.ChecksumType?.Value == "COMPOSITE",
            $"the accepted completion answered ChecksumType={Py.Repr(done.ChecksumType?.Value)}, want 'COMPOSITE'");
        using var read = await S3Fidelity.GetObject(s3, bucket, key, r => r.ChecksumMode = ChecksumMode.ENABLED);
        var data = await S3Fidelity.ReadBody(read);
        Ensure(data.AsSpan().SequenceEqual(body), $"GetObject returned {data.Length} bytes that differ from the {body.Length} uploaded");
        Ensure(read.ChecksumType?.Value == "COMPOSITE", $"GetObject answered ChecksumType={Py.Repr(read.ChecksumType?.Value)}, want 'COMPOSITE'");
    }
}
