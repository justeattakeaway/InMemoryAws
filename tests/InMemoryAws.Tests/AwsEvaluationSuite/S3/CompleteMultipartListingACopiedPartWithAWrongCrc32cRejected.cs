// Translated from behavioral/s3/check_complete_multipart_listing_a_copied_part_with_a_wrong_crc32c_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.complete-multipart-listing-a-copied-part-with-a-wrong-crc32c-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CompleteMultipartListingACopiedPartWithAWrongCrc32cRejected
{


    /// <summary>
    /// CompleteMultipartUpload naming a copied part with a CRC32C other than the one S3 computed for
    /// the copy is refused with InvalidPart and creates no object; the computed value then completes.
    /// </summary>
    [Test]
    [DisplayName("s3.complete-multipart-listing-a-copied-part-with-a-wrong-crc32c-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-cpbad-");
        await S3Fidelity.TagBucket(s3, bucket, "copied-part-digest");

        var content = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Range(0, 1500).Select(n => $"row {n:D5}|amount={n * 7 % 1000}\n")));
        await S3BucketCompare.Put(s3, bucket, "exports/rows.csv", content);

        const string key = "merged/rows.csv";
        var uploadId = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest
        {
            BucketName = bucket,
            Key = key,
            ChecksumAlgorithm = ChecksumAlgorithm.CRC32C,
        })).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortUnlessGone(s3, bucket, key, uploadId));
        Ensure(
            S3VersionedBatchDeletes.FullMatch("[!-~]+", uploadId),
            $"CreateMultipartUpload answered an UploadId of length {uploadId?.Length ?? 0}, expected a non-empty opaque token");

        var copied = await S3Fidelity.CopyPart(s3, bucket, key, uploadId!, 1, "exports/rows.csv");
        var right = S3Fidelity.Crc32CB64(content);
        Ensure(
            copied.ChecksumCRC32C == right,
            $"the copied part reported ChecksumCRC32C {Py.Repr(copied.ChecksumCRC32C)}, expected {Py.Repr(right)}");
        var wrong = S3Fidelity.Crc32CB64(content[..^1]);
        Ensure(wrong != right, "the truncated content hashed to the same CRC32C");

        var got = await S3Fidelity.ErrorPair(
            () => S3Fidelity.Complete(s3, bucket, key, uploadId!, new PartETag { PartNumber = 1, ETag = copied.ETag, ChecksumCRC32C = wrong }),
            "the request was expected to be refused but returned a response");
        var want = ("InvalidPart", "One or more of the specified parts could not be found.  The part may not " +
            "have been uploaded, or the specified entity tag may not match the part's entity tag.");
        Ensure(got == want, $"a wrong copied-part CRC32C was answered {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(want)}");

        var missing = await S3Fidelity.HeadError(s3, bucket, key, "the request was expected to be refused but returned a response");
        Ensure(missing.Code == "404", $"after the refused completion HeadObject answered {S3Fidelity.Repr(missing)}");
        var still = (await s3.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = key, UploadId = uploadId })).Parts ?? [];
        var kept = still.Select(p => (p.PartNumber, p.ChecksumCRC32C)).ToList();
        Ensure(kept.SequenceEqual([(1, right)]), $"the open upload lists {Py.Repr(kept)}, expected [(1, {Py.Repr(right)})]");

        var done = await S3Fidelity.Complete(s3, bucket, key, uploadId!, new PartETag { PartNumber = 1, ETag = copied.ETag, ChecksumCRC32C = right });
        var composite = $"{S3Fidelity.Crc32CB64(Convert.FromBase64String(right))}-1";
        Ensure(
            done.ChecksumCRC32C == composite,
            $"the accepted completion answered ChecksumCRC32C {Py.Repr(done.ChecksumCRC32C)}, expected {Py.Repr(composite)}");
        var body = await S3Fidelity.GetBytes(s3, bucket, key);
        Ensure(body.AsSpan().SequenceEqual(content), $"the completed object holds {body.Length} bytes, expected {content.Length}");
    }
}
