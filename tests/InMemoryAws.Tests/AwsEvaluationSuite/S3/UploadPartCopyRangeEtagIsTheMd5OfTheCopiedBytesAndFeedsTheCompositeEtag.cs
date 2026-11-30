// Translated from behavioral/s3/check_upload_part_copy_range_etag_is_the_md5_of_the_copied_bytes_and_feeds_the_composite_etag.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.upload-part-copy-range-etag-is-the-md5-of-the-copied-bytes-and-feeds-the-composite-etag</summary>
[Category("AwsEvaluationSuite")]
public sealed class UploadPartCopyRangeEtagIsTheMd5OfTheCopiedBytesAndFeedsTheCompositeEtag
{
    private const int Mib = 1024 * 1024;

    /// <summary>
    /// A part copied from a byte range gets the MD5 of those bytes as its ETag, and completing with
    /// each part's number and ETag yields the composite MD5-of-MD5s ETag over the assembled bytes.
    /// </summary>
    [Test]
    [DisplayName("s3.upload-part-copy-range-etag-is-the-md5-of-the-copied-bytes-and-feeds-the-composite-etag")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-rangecopy-");

        var origin = Enumerable.Range(0, 7 * Mib).Select(i => (byte)(((i * 13) + 5) % 241)).ToArray();
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "origin.bin", InputStream = new MemoryStream(origin) });

        const string target = "joined.bin";
        var uploadId = (await s3.InitiateMultipartUploadAsync(bucket, target)).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortQuietly(s3, bucket, target, uploadId));

        // The copied range starts mid-object, so its digest differs from the source's own ETag.
        const int first = Mib;
        const int last = (6 * Mib) - 1;
        var window = origin[first..(last + 1)];
        var copy = await S3Fidelity.CopyPart(s3, bucket, target, uploadId, 1, "origin.bin", r =>
        {
            r.FirstByte = first;
            r.LastByte = last;
        });
        var wantCopyEtag = $"\"{S3Fidelity.Md5Hex(window)}\"";
        Ensure(copy.ETag == wantCopyEtag, $"the copied part's ETag is {Py.Repr(copy.ETag)}, expected the MD5 of the copied range {Py.Repr(wantCopyEtag)}");

        var trailer = "closing-bytes-of-the-object"u8.ToArray();
        var up = await s3.UploadPartAsync(new UploadPartRequest { BucketName = bucket, Key = target, UploadId = uploadId, PartNumber = 2, InputStream = new MemoryStream(trailer) });
        Ensure(up.ETag == $"\"{S3Fidelity.Md5Hex(trailer)}\"", $"the uploaded part's ETag is {Py.Repr(up.ETag)}, expected the MD5 of its body");

        var listed = (await s3.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = target, UploadId = uploadId })).Parts ?? [];
        var seen = listed.Select(p => (p.PartNumber, p.ETag, p.Size)).ToList();
        Ensure(
            seen is [var one, var two] && one == (1, wantCopyEtag, window.Length) && two == (2, up.ETag, trailer.Length),
            $"ListParts returned {Py.Repr(seen)}, expected the copied range and the trailer with their ETags and sizes");

        var done = await s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest
        {
            BucketName = bucket,
            Key = target,
            UploadId = uploadId,
            PartETags = [S3Fidelity.Part(1, copy.ETag), S3Fidelity.Part(2, up.ETag)],
        });
        byte[] digests = [.. S3Fidelity.Md5(window), .. S3Fidelity.Md5(trailer)];
        var wantEtag = $"\"{S3Fidelity.Md5Hex(digests)}-2\"";
        Ensure(done.ETag == wantEtag, $"the completed object's ETag is {Py.Repr(done.ETag)}, expected the composite {Py.Repr(wantEtag)}");

        var head = await s3.GetObjectMetadataAsync(bucket, target);
        Ensure(
            (head.ETag, head.ContentLength) == (wantEtag, window.Length + trailer.Length),
            $"HeadObject reports ETag {Py.Repr(head.ETag)} and {head.ContentLength} bytes, expected {Py.Repr(wantEtag)} and {window.Length + trailer.Length}");
        using var partOne = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = target, PartNumber = 1 });
        var body = await S3Fidelity.ReadBody(partOne);
        var match = body.AsSpan().SequenceEqual(window);
        Ensure(
            (match, partOne.PartsCount) == (true, 2),
            $"GetObject PartNumber=1 returned {body.Length} bytes (match={Py.Repr(match)}) and PartsCount {Py.Repr(partOne.PartsCount)}, expected the copied range and 2 parts");
    }
}
