// Translated from behavioral/s3/check_complete_xxhash64_upload_citing_the_whole_source_digest_for_a_ranged_copy_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.complete-xxhash64-upload-citing-the-whole-source-digest-for-a-ranged-copy-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CompleteXxhash64UploadCitingTheWholeSourceDigestForARangedCopyRejected
{
    private const string Check = "complete-xxhash64-upload-citing-the-whole-source-digest-for-a-ranged-copy-rejected";
    private const string InvalidPart =
        "One or more of the specified parts could not be found.  The part may not have been uploaded, " +
        "or the specified entity tag may not match the part's entity tag.";

    private static string Xxh64B64(byte[] data) => S3Fidelity.AnnotationChecksum("XXHASH64", data);

    /// <summary>
    /// Completing an XXHASH64 upload whose ranged UploadPartCopy part is cited with the whole
    /// source's XXH64 is refused with InvalidPart; the copied range's own XXH64 completes it.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_UploadPartCopy.html
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_CompleteMultipartUpload.html
    /// </summary>
    [Test]
    [DisplayName("s3.complete-xxhash64-upload-citing-the-whole-source-digest-for-a-ranged-copy-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-xxh64rng-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        var source = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Range(0, 400).Select(i => $"record {i:D5};")));
        await S3BucketCompare.Put(s3, bucket, "in/records.txt", source);
        const int start = 130, end = 2599;
        var piece = source[start..(end + 1)];
        var (whole, own) = (Xxh64B64(source), Xxh64B64(piece));
        Ensure(whole != own, "the range and the source share an XXH64; choose another range");

        const string key = "out/slice.txt";
        var uploadId = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest
        {
            BucketName = bucket,
            Key = key,
            ChecksumAlgorithm = ChecksumAlgorithm.XXHASH64,
        })).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortUnlessGone(s3, bucket, key, uploadId));
        Ensure(uploadId?.Length is >= 1 and <= 2048, $"CreateMultipartUpload answered UploadId={Py.Repr(uploadId)}, want a non-empty opaque token");
        var copied = await S3Fidelity.CopyPart(s3, bucket, key, uploadId!, 1, "in/records.txt", r => (r.FirstByte, r.LastByte) = (start, end));
        Ensure(
            copied.ChecksumXXHASH64 == own,
            $"UploadPartCopy answered ChecksumXXHASH64={Py.Repr(copied.ChecksumXXHASH64)}, " +
            $"the copied range's XXH64 is {Py.Repr(own)}");

        var (code, message, status) = await S3Fidelity.RefusalWithStatus(
            () => S3Fidelity.Complete(s3, bucket, key, uploadId!, new PartETag { PartNumber = 1, ETag = copied.ETag, ChecksumXXHASH64 = whole }),
            "the call was expected to be refused but answered a response");
        Ensure(
            (code, message) == ("InvalidPart", InvalidPart),
            $"completing with the whole source's XXH64 for part 1 answered {S3Fidelity.Repr((code, message))}");
        Ensure(status == 400, $"the InvalidPart refusal answered HTTP {status}, want 400");

        var absent = await S3Fidelity.HeadError(s3, bucket, key, "the call was expected to be refused but answered a response");
        Ensure(absent.Code == "404", $"after the refused completion HeadObject answered {S3Fidelity.Repr(absent)}, want ('404', 404)");
        var listed = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, Prefix = key });
        Ensure(
            listed.KeyCount == 0,
            $"after the refused completion ListObjectsV2 listed {Py.Repr(S3Listing.Keys(listed))}, want no key");
        var still = await s3.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = key, UploadId = uploadId });
        var kept = (still.Parts ?? []).Select(p => (p.PartNumber, p.Size, p.ChecksumXXHASH64)).ToList();
        Ensure(
            kept.SequenceEqual([(1, piece.Length, own)]),
            $"the upload kept parts {Py.Repr(kept)} after the refusal, want [(1, {piece.Length}, {Py.Repr(own)})]");

        await S3Fidelity.Complete(s3, bucket, key, uploadId!, new PartETag { PartNumber = 1, ETag = copied.ETag, ChecksumXXHASH64 = own });
        using var read = await S3Fidelity.GetObject(s3, bucket, key, r => r.ChecksumMode = ChecksumMode.ENABLED);
        var data = await S3Fidelity.ReadBody(read);
        Ensure(data.AsSpan().SequenceEqual(piece), $"the completed object is {data.Length} bytes that differ from the copied range");
        Ensure(
            read.ChecksumXXHASH64 == $"{Xxh64B64(Convert.FromBase64String(own))}-1",
            $"GetObject answered ChecksumXXHASH64={Py.Repr(read.ChecksumXXHASH64)}, want the one-part composite");
    }
}
