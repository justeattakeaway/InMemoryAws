// Translated from behavioral/s3/check_append_to_multipart_object_at_first_part_end_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Security.Cryptography;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.append-to-multipart-object-at-first-part-end-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class AppendToMultipartObjectAtFirstPartEndRejected
{
    private const int PartSize = 5 * 1024 * 1024; // every part but the last is at least 5 MiB

    /// <summary>
    /// A directory bucket is pinned to one Availability Zone by its zone id, which is fixed per
    /// Region and offers S3 Express One Zone only in some zones; these are zones that offer it.
    /// </summary>
    private static readonly Dictionary<string, string> ExpressZone = new(StringComparer.Ordinal)
    {
        ["us-east-1"] = "use1-az4",
        ["us-east-2"] = "use2-az1",
        ["us-west-2"] = "usw2-az1",
        ["eu-west-1"] = "euw1-az1",
        ["ap-northeast-1"] = "apne1-az1",
    };

    /// <summary>
    /// An object built by a two-part multipart upload takes an append only at its full size: an
    /// append at the first part's end is refused with InvalidWriteOffset and leaves the object as it
    /// was, and one at the full size lands after both parts.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/directory-buckets-objects-append.html
    /// </summary>
    [Test]
    [DisplayName("s3.append-to-multipart-object-at-first-part-end-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        Ensure(ExpressZone.ContainsKey(ctx.Region), $"no S3 Express One Zone zone id is listed for Region {Py.Repr(ctx.Region)}");
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.ZonalDirectoryBucket(ctx, "sim2real-mpa-", ExpressZone);

        const string key = "segments/joined.log";
        var first = S3Fidelity.RepeatText("first-part-", PartSize / 11 + 1)[..PartSize];
        var second = S3Fidelity.RepeatText("second-part-tail\n", 64);
        var uploadId = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest
        {
            BucketName = bucket,
            Key = key,
            ChecksumAlgorithm = ChecksumAlgorithm.CRC32,
        })).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortUnlessGone(s3, bucket, key, uploadId));
        Ensure(
            S3VersionedBatchDeletes.FullMatch(@"\S+", uploadId),
            $"CreateMultipartUpload returned an UploadId of {uploadId?.Length ?? 0} characters, expected a non-empty token");
        var parts = new List<PartETag>();
        foreach (var (number, chunk) in new[] { (1, first), (2, second) })
        {
            var resp = await s3.UploadPartAsync(new UploadPartRequest
            {
                BucketName = bucket,
                Key = key,
                UploadId = uploadId,
                PartNumber = number,
                InputStream = new MemoryStream(chunk),
                ChecksumAlgorithm = ChecksumAlgorithm.CRC32,
            });
            var etag = resp.ETag;
            Ensure(
                S3VersionedBatchDeletes.FullMatch("\"[^\"\\s]+\"", etag),
                $"part {number} returned ETag {Py.Repr(etag)}, expected a double-quoted token");
            var crc = resp.ChecksumCRC32;
            var wantCrc = S3Fidelity.Crc32B64(chunk);
            Ensure(
                S3VersionedBatchDeletes.FullMatch("[A-Za-z0-9+/]{6}==", crc) && crc == wantCrc,
                $"part {number} returned ChecksumCRC32 {Py.Repr(crc)}, expected {Py.Repr(wantCrc)}, the CRC32 of its bytes");
            parts.Add(new PartETag { PartNumber = number, ETag = etag, ChecksumCRC32 = crc });
        }

        await S3Fidelity.Complete(s3, bucket, key, uploadId!, [.. parts]);
        byte[] joined = [.. first, .. second];
        var head = await s3.GetObjectMetadataAsync(bucket, key);
        Ensure(head.ContentLength == joined.Length, $"the completed object is {head.ContentLength} bytes, expected {joined.Length}");

        // The first part's end is a real offset inside the object, not its size.
        var got = await S3Fidelity.ErrorPair(
            () => S3Fidelity.Append(s3, bucket, key, "stale\n"u8.ToArray(), first.Length), "expected the request to be refused, but it succeeded");
        Ensure(
            got == ("InvalidWriteOffset", "The write offset value that you specified does not match the current object size."),
            $"an append at the first part's end ({first.Length} of {joined.Length} bytes) gave {S3Fidelity.Repr(got)}");
        var afterRefusal = await S3Fidelity.GetBytes(s3, bucket, key);
        Ensure(
            SHA256.HashData(afterRefusal).AsSpan().SequenceEqual(SHA256.HashData(joined)),
            $"the refused append changed the object: {afterRefusal.Length} bytes, expected {joined.Length}");

        var tail = "appended-after-both-parts\n"u8.ToArray();
        var appended = await S3Fidelity.Append(s3, bucket, key, tail, joined.Length);
        var expected = joined.Length + tail.Length;
        Ensure(appended.Size == expected, $"the append reported Size {Py.Repr(appended.Size)}, expected {expected}");
        var final = await S3Fidelity.GetBytes(s3, bucket, key);
        Ensure(final.Length == expected, $"the appended object is {final.Length} bytes, expected {expected}");
        Ensure(final.AsSpan(0, first.Length).SequenceEqual(first), "the first part's bytes changed after the append");
        Ensure(final.AsSpan(first.Length, second.Length).SequenceEqual(second), "the second part's bytes changed after the append");
        Ensure(
            final.AsSpan(joined.Length).SequenceEqual(tail),
            $"the bytes after both parts are {Py.Repr(final[joined.Length..])}, expected {Py.Repr(tail)}");
    }
}
