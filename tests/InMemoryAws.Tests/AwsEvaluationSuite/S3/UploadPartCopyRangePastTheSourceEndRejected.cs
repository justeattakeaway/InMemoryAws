// Translated from behavioral/s3/check_upload_part_copy_range_past_the_source_end_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.upload-part-copy-range-past-the-source-end-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UploadPartCopyRangePastTheSourceEndRejected
{
    private const string Check = "upload-part-copy-range-past-the-source-end-rejected";
    private const string SrcKey = "archive/source.bin";
    private const string DstKey = "archive/copy.bin";

    // A range copy needs a source larger than 5 MB.
    private static readonly byte[] Source =
        [.. Enumerable.Repeat(Enumerable.Range(0, 256).Select(i => (byte)i), 5 * 1024 * 4).SelectMany(b => b), .. "tail-sixteen-byt"u8];

    /// <summary>
    /// UploadPartCopy refuses a CopySourceRange ending one byte past the source and records no
    /// part, while the range ending on the source's last byte copies it whole into the new object.
    /// </summary>
    [Test]
    [DisplayName("s3.upload-part-copy-range-past-the-source-end-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-behav-cprange-");

        var size = Source.Length;
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = SrcKey, InputStream = new MemoryStream(Source) });

        var uploadId = (await s3.InitiateMultipartUploadAsync(bucket, DstKey)).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortQuietly(s3, bucket, DstKey, uploadId));

        var pastEnd = $"bytes=0-{size}";
        var got = await S3Fidelity.ErrorPair(
            () => S3Fidelity.CopyPart(s3, bucket, DstKey, uploadId, 1, SrcKey, r =>
            {
                r.FirstByte = 0;
                r.LastByte = size;
            }),
            "the request was accepted where a refusal was expected");
        var want = ("InvalidArgument", $"Range specified is not valid for source object of size: {size}");
        Ensure(got == want, $"UploadPartCopy with {pastEnd} of a {size}-byte source answered {Py.Repr(got)}");

        var pending = (await s3.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = DstKey, UploadId = uploadId })).Parts ?? [];
        Ensure(pending.Count == 0, $"the refused range copy was recorded as a part: {Py.Repr(pending.Select(p => p.PartNumber).ToList())}");

        var whole = $"bytes=0-{size - 1}";
        var copied = await S3Fidelity.CopyPart(s3, bucket, DstKey, uploadId, 1, SrcKey, r =>
        {
            r.FirstByte = 0;
            r.LastByte = size - 1;
        });
        var digest = S3Fidelity.Md5(Source);
        Ensure(
            copied.ETag == $"\"{Convert.ToHexStringLower(digest)}\"",
            $"copying {whole} answered part ETag {Py.Repr(copied.ETag)}, expected the source MD5 {Py.Repr(Convert.ToHexStringLower(digest))}");

        var listed = (await s3.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = DstKey, UploadId = uploadId })).Parts ?? [];
        var seen = listed.Select(p => (p.PartNumber, p.Size)).ToList();
        Ensure(seen is [var only] && only == (1, size), $"ListParts shows {Py.Repr(seen)}; expected only part 1 of {size} bytes");

        var done = await s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest { BucketName = bucket, Key = DstKey, UploadId = uploadId, PartETags = [S3Fidelity.Part(1, copied.ETag)] });
        var composite = S3Fidelity.Md5Hex(digest);
        Ensure(done.ETag == $"\"{composite}-1\"", $"the completed copy's ETag is {Py.Repr(done.ETag)}, expected the one-part form {Py.Repr(composite)}-1");

        using var served = await s3.GetObjectAsync(bucket, DstKey);
        var body = await S3Fidelity.ReadBody(served);
        Ensure(body.AsSpan().SequenceEqual(Source), $"the assembled object holds {body.Length} bytes that differ from the {size}-byte source");
    }
}
