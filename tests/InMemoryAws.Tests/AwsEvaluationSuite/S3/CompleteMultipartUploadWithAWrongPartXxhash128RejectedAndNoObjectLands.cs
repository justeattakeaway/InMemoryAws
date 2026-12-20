// Translated from behavioral/s3/check_complete_multipart_upload_with_a_wrong_part_xxhash128_rejected_and_no_object_lands.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.IO.Hashing;
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.complete-multipart-upload-with-a-wrong-part-xxhash128-rejected-and-no-object-lands</summary>
[Category("AwsEvaluationSuite")]
public sealed class CompleteMultipartUploadWithAWrongPartXxhash128RejectedAndNoObjectLands
{
    private const string Check = "complete-multipart-upload-with-a-wrong-part-xxhash128-rejected-and-no-object-lands";
    private const string Key = "assembled/report.tar";

    /// <summary>Base64 of the XXH3-128 (seed 0) digest of <paramref name="data"/>.</summary>
    private static string Xxh3128(byte[] data) => Convert.ToBase64String(XxHash128.Hash(data));

    /// <summary>
    /// CompleteMultipartUpload refuses a part list whose XXHASH128 for one part differs from the digest
    /// UploadPart stored, writes no object and keeps the upload open; the stored digests then complete it.
    /// </summary>
    [Test]
    [DisplayName("s3.complete-multipart-upload-with-a-wrong-part-xxhash128-rejected-and-no-object-lands")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-cx128-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        var uploadId = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = Key, ChecksumAlgorithm = ChecksumAlgorithm.XXHASH128 })).UploadId;
        byte[] first = [.. Enumerable.Repeat((byte)0x5a, 5 * 1024 * 1024)];
        var second = Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("trailing segment of the archive\n", 33)));
        var sent = new List<PartETag>();
        foreach (var (number, body) in new[] { (1, first), (2, second) })
        {
            // ChecksumAlgorithm=XXHASH128: the .NET SDK computes no XXHASH, so the digest botocore sends is given.
            var output = await s3.UploadPartAsync(new UploadPartRequest
            {
                BucketName = bucket,
                Key = Key,
                UploadId = uploadId,
                PartNumber = number,
                InputStream = new MemoryStream(body),
                ChecksumAlgorithm = ChecksumAlgorithm.XXHASH128,
                ChecksumXXHASH128 = Xxh3128(body),
            });
            sent.Add(new PartETag { PartNumber = number, ETag = output.ETag, ChecksumXXHASH128 = Xxh3128(body) });
        }

        // Part 2 claims part 1's digest: a well-formed XXHASH128 that is not the one stored for it.
        PartETag[] swapped = [sent[0], new PartETag { PartNumber = 2, ETag = sent[1].ETag, ChecksumXXHASH128 = sent[0].ChecksumXXHASH128 }];
        var got = await S3Fidelity.RefusalWithStatus(
            () => s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest { BucketName = bucket, Key = Key, UploadId = uploadId, PartETags = [.. swapped] }),
            "S3 accepted a part list whose XXHASH128 for part 2 is part 1's");
        var want = (
            (string?)"InvalidPart",
            (string?)"One or more of the specified parts could not be found.  The part may not have been uploaded, "
            + "or the specified entity tag may not match the part's entity tag.",
            400);
        Ensure(got == want, $"CompleteMultipartUpload with a wrong part XXHASH128: expected {S3Fidelity.Repr(want)}, got {S3Fidelity.Repr(got)}");

        var missing = await S3Fidelity.Error(() => s3.GetObjectMetadataAsync(bucket, Key), "S3 accepted a HeadObject of an uncompleted key");
        var (missingCode, _) = S3Fidelity.HeadError(missing);
        Ensure(
            missingCode == "404" && (int)missing.StatusCode == 404,
            $"HeadObject after the refusal gave {S3Fidelity.Repr(S3Fidelity.HeadError(missing))}, expected 404");
        var pending = await s3.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = Key, UploadId = uploadId });
        var numbers = (pending.Parts ?? []).Select(p => p.PartNumber ?? 0).ToList();
        Ensure(numbers.SequenceEqual([1, 2]), $"after the refusal the upload lists parts {Py.Repr(numbers)}, expected [1, 2]");

        await s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest { BucketName = bucket, Key = Key, UploadId = uploadId, PartETags = sent });
        var head = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = Key, PartNumber = 2, ChecksumMode = ChecksumMode.ENABLED });
        var seen = (head.ChecksumXXHASH128, head.PartsCount, head.ContentLength);
        var wantHead = ((string?)Xxh3128(second), (int?)2, (long)second.Length);
        Ensure(seen == wantHead, $"HeadObject part 2 (digest, parts, length) {Py.Repr(seen)}, expected {Py.Repr(wantHead)}");
    }
}
