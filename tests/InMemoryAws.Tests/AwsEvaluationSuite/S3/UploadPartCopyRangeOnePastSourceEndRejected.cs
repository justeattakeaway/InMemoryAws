// Translated from behavioral/s3/check_upload_part_copy_range_one_past_source_end_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.upload-part-copy-range-one-past-source-end-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UploadPartCopyRangeOnePastSourceEndRejected
{
    private const string Check = "upload-part-copy-range-one-past-source-end-rejected";
    private const int SourceSize = 6 * 1024 * 1024;
    private static readonly byte[] Source = [.. Enumerable.Range(0, SourceSize).Select(i => (byte)(((i * 31) + 7) % 251))];

    /// <summary>
    /// UploadPartCopy refuses a CopySourceRange whose last byte is one past the source's end and
    /// stores no part; the range ending on the final byte copies those exact bytes into the object.
    /// </summary>
    [Test]
    [DisplayName("s3.upload-part-copy-range-one-past-source-end-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-behav-s3-upcr-");

        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "source.bin", InputStream = new MemoryStream(Source) });
        var upload = (await s3.InitiateMultipartUploadAsync(bucket, "assembled.bin")).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortQuietly(s3, bucket, "assembled.bin", upload));

        var got = await S3Fidelity.ErrorPair(
            () => S3Fidelity.CopyPart(s3, bucket, "assembled.bin", upload, 1, "source.bin", r =>
            {
                r.FirstByte = 0;
                r.LastByte = SourceSize;
            }),
            "the call was accepted");
        var expected = ("InvalidArgument", $"Range specified is not valid for source object of size: {SourceSize}");
        Ensure(got == expected, $"a range one byte past the source end gave {Py.Repr(got)}, expected {Py.Repr(expected)}");

        var parts = (await s3.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = "assembled.bin", UploadId = upload })).Parts ?? [];
        Ensure(parts.Count == 0, $"the refused copy left parts behind: {Py.Repr(parts.Select(p => p.PartNumber).ToList())}");

        var copied = await S3Fidelity.CopyPart(s3, bucket, "assembled.bin", upload, 1, "source.bin", r =>
        {
            r.FirstByte = 0;
            r.LastByte = SourceSize - 1;
        });
        var etag = copied.ETag;
        var wantEtag = $"\"{S3Fidelity.Md5Hex(Source)}\"";
        Ensure(etag == wantEtag, $"the copied part's ETag is {Py.Repr(etag)}, expected the MD5 {Py.Repr(wantEtag)}");

        var listed = (await s3.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = "assembled.bin", UploadId = upload })).Parts ?? [];
        var sizes = listed.Select(p => (p.PartNumber, p.Size)).ToList();
        Ensure(sizes is [var only] && only == (1, SourceSize), $"ListParts reported {Py.Repr(sizes)}, expected [(1, {SourceSize})]");

        await s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest { BucketName = bucket, Key = "assembled.bin", UploadId = upload, PartETags = [S3Fidelity.Part(1, etag)] });
        using var read = await s3.GetObjectAsync(bucket, "assembled.bin");
        var body = await S3Fidelity.ReadBody(read);
        Ensure(
            body.Length == SourceSize && body.AsSpan().SequenceEqual(Source),
            $"the assembled object holds {body.Length} bytes that differ from the source's {SourceSize}");
    }
}
