// Translated from behavioral/s3/check_upload_part_copy_ignores_range_header_and_copies_whole_source.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.upload-part-copy-ignores-range-header-and-copies-whole-source</summary>
[Category("AwsEvaluationSuite")]
public sealed class UploadPartCopyIgnoresRangeHeaderAndCopiesWholeSource
{
    private const string Check = "upload-part-copy-ignores-range-header-and-copies-whole-source";
    private const int Mib = 1024 * 1024;
    private const int Slice = 5 * Mib; // the smallest size a non-final part may have
    private static readonly byte[] Source = [.. Enumerable.Range(0, Slice + 4099).Select(i => (byte)(((i * 7) + 3) % 251))];

    /// <summary>
    /// CompleteMultipartUpload over a 5 MiB copy-range slice part and a whole-source part (sent with a
    /// plain Range header) yields an object whose bytes are slice + source and whose ETag is the
    /// two-part composite of those parts' MD5s.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_UploadPartCopy.html
    /// </summary>
    [Test]
    [DisplayName("s3.upload-part-copy-ignores-range-header-and-copies-whole-source")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);

        // _with_header(s3, "UploadPartCopy", "Range", "bytes=0-3"): a before-sign handler, installed
        // only around the second part copy.
        string? extraRange = null;
        var s3 = ctx.S3ClientBeforeSign(request =>
        {
            if (extraRange is not null && request.OriginalRequest is CopyPartRequest)
            {
                request.Headers["Range"] = extraRange;
            }
        });
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-behav-mpc-");

        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "source.bin", InputStream = new MemoryStream(Source) });
        var upload = (await s3.InitiateMultipartUploadAsync(bucket, "assembled.bin")).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortQuietly(s3, bucket, "assembled.bin", upload));

        var first = await S3Fidelity.CopyPart(s3, bucket, "assembled.bin", upload, 1, "source.bin", r =>
        {
            r.FirstByte = 0;
            r.LastByte = Slice - 1;
        });
        CopyPartResponse second;
        extraRange = "bytes=0-3";
        try
        {
            second = await S3Fidelity.CopyPart(s3, bucket, "assembled.bin", upload, 2, "source.bin");
        }
        finally
        {
            extraRange = null;
        }

        var sliceMd5 = S3Fidelity.Md5Hex(Source[..Slice]);
        var wholeMd5 = S3Fidelity.Md5Hex(Source);
        var got = (first.ETag.Trim('"'), second.ETag.Trim('"'));
        Ensure(
            got == (sliceMd5, wholeMd5),
            $"part ETags were {Py.Repr(got)}; expected the slice's MD5 {Py.Repr(sliceMd5)} and the whole source's "
            + $"{Py.Repr(wholeMd5)} (a Range header must not narrow the copy)");

        var parts = (await s3.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = "assembled.bin", UploadId = upload })).Parts ?? [];
        var sizes = parts.ToDictionary(p => p.PartNumber ?? 0, p => p.Size ?? 0);
        Ensure(
            sizes.Count == 2 && sizes.GetValueOrDefault(1) == Slice && sizes.GetValueOrDefault(2) == Source.Length,
            $"ListParts sizes were {Py.Repr(sizes)}");

        await s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest
        {
            BucketName = bucket,
            Key = "assembled.bin",
            UploadId = upload,
            PartETags = [S3Fidelity.Part(1, first.ETag), S3Fidelity.Part(2, second.ETag)],
        });

        using var obj = await s3.GetObjectAsync(bucket, "assembled.bin");
        var body = await S3Fidelity.ReadBody(obj);
        byte[] want = [.. Source[..Slice], .. Source];
        var matches = body.AsSpan().SequenceEqual(want);
        Ensure(
            (body.Length, matches) == (want.Length, true),
            $"assembled object is {body.Length} bytes (matches slice+source: {Py.Repr(matches)}); expected {want.Length} bytes");
        var composite = S3Fidelity.Md5Hex([.. Convert.FromHexString(sliceMd5), .. Convert.FromHexString(wholeMd5)]) + "-2";
        Ensure(obj.ETag.Trim('"') == composite, $"assembled ETag {Py.Repr(obj.ETag)}, expected the two-part composite {Py.Repr(composite)}");
    }
}
