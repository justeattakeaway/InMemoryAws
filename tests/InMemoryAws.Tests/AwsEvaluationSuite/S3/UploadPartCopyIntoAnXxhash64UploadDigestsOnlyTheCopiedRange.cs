// Translated from behavioral/s3/check_upload_part_copy_into_an_xxhash64_upload_digests_only_the_copied_range.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.upload-part-copy-into-an-xxhash64-upload-digests-only-the-copied-range</summary>
[Category("AwsEvaluationSuite")]
public sealed class UploadPartCopyIntoAnXxhash64UploadDigestsOnlyTheCopiedRange
{
    private const string Check = "upload-part-copy-into-an-xxhash64-upload-digests-only-the-copied-range";
    private const int HeadLength = 5 * 1024 * 1024;

    /// <summary>
    /// UploadPartCopy into an XXHASH64 upload returns, and ListParts stores, the XXH64 of the copied
    /// byte range alone; the completed object's checksum joins those range digests with the part count.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_UploadPartCopy.html
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/checking-object-integrity-upload.html
    /// </summary>
    [Test]
    [DisplayName("s3.upload-part-copy-into-an-xxhash64-upload-digests-only-the-copied-range")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-xxh64copy-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        var tail = S3Fidelity.RepeatText("|trailer-block|", 300);
        byte[] source = [.. Enumerable.Range(0, HeadLength).Select(i => (byte)(7 + (i % 243))), .. tail];
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "src/blob.bin", InputStream = new MemoryStream(source) });

        (int Start, int End)[] ranges = [(0, HeadLength - 1), (HeadLength, source.Length - 1)];
        var pieces = ranges.Select(r => source[r.Start..(r.End + 1)]).ToList();
        var digests = pieces.Select(Xxh64).ToList();
        Ensure(!digests.Contains(Xxh64(source)), "a range digest equals the whole source's; choose other bytes");

        const string key = "dst/assembled.bin";
        var created = await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = key, ChecksumAlgorithm = ChecksumAlgorithm.XXHASH64 });
        var uploadId = created.UploadId;
        Ensure(uploadId is { Length: >= 1 and <= 2048 }, $"CreateMultipartUpload answered UploadId={Py.Repr(uploadId)}, want a non-empty opaque token");
        ctx.OnCleanup(S3Fidelity.AbortUnlessGone(s3, bucket, key, uploadId));
        Ensure(
            created.ChecksumType?.Value == "COMPOSITE",
            $"an XXHASH64 upload answered ChecksumType={Py.Repr(created.ChecksumType?.Value)}, want 'COMPOSITE'");

        var finished = new List<PartETag>();
        for (var number = 1; number <= ranges.Length; number++)
        {
            var (start, end) = ranges[number - 1];
            var digest = digests[number - 1];
            var copied = await S3CopiedRanges.Copy(s3, bucket, key, uploadId, number, "src/blob.bin", start, end);
            Ensure(
                copied.ChecksumXXHASH64 == digest,
                $"UploadPartCopy {number} answered ChecksumXXHASH64={Py.Repr(copied.ChecksumXXHASH64)}; the XXH64 of bytes {start}-{end} is {Py.Repr(digest)}");
            finished.Add(new PartETag { PartNumber = number, ETag = copied.ETag, ChecksumXXHASH64 = digest });
        }

        var listed = await s3.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = key, UploadId = uploadId });
        List<(int? Number, long? Size, string? Checksum)> stored = [.. (listed.Parts ?? []).Select(p => (p.PartNumber, p.Size, p.ChecksumXXHASH64))];
        List<(int? Number, long? Size, string? Checksum)> want = [.. pieces.Select((p, i) => ((int?)(i + 1), (long?)p.Length, (string?)digests[i]))];
        Ensure(stored.SequenceEqual(want), $"ListParts returned {Py.Repr(stored)}, want {Py.Repr(want)}");

        await S3Fidelity.Complete(s3, bucket, key, uploadId, [.. finished]);

        var composite = $"{Xxh64([.. digests.SelectMany(Convert.FromBase64String)])}-{digests.Count}";
        var got = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = key, ChecksumMode = ChecksumMode.ENABLED });
        var seen = (got.ChecksumXXHASH64, got.ChecksumType?.Value, got.ContentLength);
        Ensure(seen == (composite, "COMPOSITE", source.Length), $"HeadObject answered {seen}, want {(composite, "COMPOSITE", source.Length)}");
        var body = await S3Fidelity.GetBytes(s3, bucket, key);
        Ensure(body.SequenceEqual(source), $"the assembled object is {body.Length} bytes that differ from the source");
    }

    private static string Xxh64(byte[] data) => S3Fidelity.AnnotationChecksum("XXHASH64", data);
}
