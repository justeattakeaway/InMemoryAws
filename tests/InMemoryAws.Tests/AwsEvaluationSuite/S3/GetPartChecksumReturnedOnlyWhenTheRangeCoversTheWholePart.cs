// Translated from behavioral/s3/check_get_part_checksum_returned_only_when_the_range_covers_the_whole_part.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.get-part-checksum-returned-only-when-the-range-covers-the-whole-part</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetPartChecksumReturnedOnlyWhenTheRangeCoversTheWholePart
{
    private const string Check = "get-part-checksum-returned-only-when-the-range-covers-the-whole-part";

    /// <summary>
    /// With ChecksumMode ENABLED, GetPart returns the part's stored CRC32C for the whole part or a
    /// range spanning it, and no checksum for a range covering only some of its bytes.
    /// </summary>
    [Test]
    [DisplayName("s3.get-part-checksum-returned-only-when-the-range-covers-the-whole-part")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-gpcksum-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        const string key = "telemetry/batch-07.jsonl";
        var data = Encoding.ASCII.GetBytes(string.Concat(Enumerable.Range(0, 40).Select(n => $"{{\"sensor\": {n}, \"reading\": {n * n % 97}}}\n")));
        var expected = S3Fidelity.Crc32CB64(data);
        var uploadId = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = key, ChecksumAlgorithm = ChecksumAlgorithm.CRC32C })).UploadId;
        var sent = await s3.UploadPartAsync(new UploadPartRequest
        {
            BucketName = bucket,
            Key = key,
            UploadId = uploadId,
            PartNumber = 1,
            InputStream = new MemoryStream(data),
            ChecksumAlgorithm = ChecksumAlgorithm.CRC32C,
        });
        Ensure(sent.ChecksumCRC32C == expected, $"UploadPart reported ChecksumCRC32C {Py.Repr(sent.ChecksumCRC32C)}, expected {Py.Repr(expected)}");
        await s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest
        {
            BucketName = bucket,
            Key = key,
            UploadId = uploadId,
            PartETags = [new PartETag { PartNumber = 1, ETag = sent.ETag, ChecksumCRC32C = expected }],
        });

        var want = new SortedDictionary<string, string>(StringComparer.Ordinal) { ["ChecksumCRC32C"] = expected };
        var (full, fullBody) = await S3Fidelity.GetPart(s3, bucket, key, uploadId, 1, checksumMode: true);
        Ensure(fullBody.SequenceEqual(data), "the whole part read back different bytes");
        Ensure(
            S3Fidelity.PartChecksums(full).SequenceEqual(want),
            $"the whole-part read reported checksums {Py.Repr(S3Fidelity.PartChecksums(full))}, expected CRC32C {Py.Repr(expected)}");

        var (partial, partialBody) = await S3Fidelity.GetPart(s3, bucket, key, uploadId, 1, "bytes=0-29", checksumMode: true);
        Ensure(partialBody.SequenceEqual(data[..30]), "the 30-byte range read back different bytes");
        Ensure(partial.ContentRange == $"bytes 0-29/{data.Length}", $"the partial range came with ContentRange {Py.Repr(partial.ContentRange)}");
        Ensure(S3Fidelity.PartChecksums(partial).Count == 0, $"a range covering 30 of {data.Length} bytes reported checksums {Py.Repr(S3Fidelity.PartChecksums(partial))}");

        // Ranges that reach the part's last byte but skip its first ones are still partial reads.
        var last = data.Length - 1;
        foreach (var (header, first) in new[] { ("bytes=10-", 10), ("bytes=-10", data.Length - 10) })
        {
            var (tail, tailBody) = await S3Fidelity.GetPart(s3, bucket, key, uploadId, 1, header, checksumMode: true);
            Ensure(tailBody.SequenceEqual(data[first..]), $"Range {Py.Repr(header)} read back different bytes");
            Ensure(tail.ContentRange == $"bytes {first}-{last}/{data.Length}", $"Range {Py.Repr(header)} came with ContentRange {Py.Repr(tail.ContentRange)}");
            Ensure(
                S3Fidelity.PartChecksums(tail).Count == 0,
                $"Range {Py.Repr(header)}, ending at the part's last byte, reported checksums {Py.Repr(S3Fidelity.PartChecksums(tail))}");
        }

        var (exact, exactBody) = await S3Fidelity.GetPart(s3, bucket, key, uploadId, 1, $"bytes=0-{last}", checksumMode: true);
        Ensure(exactBody.SequenceEqual(data), $"Range bytes=0-{last} did not return the whole part");
        Ensure(exact.ContentRange == $"bytes 0-{last}/{data.Length}", $"Range bytes=0-{last} came with ContentRange {Py.Repr(exact.ContentRange)}");
        Ensure(
            S3Fidelity.PartChecksums(exact).SequenceEqual(want),
            $"Range bytes=0-{last}, naming every byte of the part, reported checksums "
            + $"{Py.Repr(S3Fidelity.PartChecksums(exact))}, expected CRC32C {Py.Repr(expected)}");

        var (spanning, spanningBody) = await S3Fidelity.GetPart(s3, bucket, key, uploadId, 1, $"bytes=-{data.Length + 64}", checksumMode: true);
        Ensure(spanningBody.SequenceEqual(data), "a suffix wider than the part did not return the whole part");
        Ensure(spanning.ContentRange == $"bytes 0-{data.Length - 1}/{data.Length}", $"the spanning suffix came with ContentRange {Py.Repr(spanning.ContentRange)}");
        Ensure(
            S3Fidelity.PartChecksums(spanning).SequenceEqual(want),
            $"a range spanning the whole part reported checksums {Py.Repr(S3Fidelity.PartChecksums(spanning))}, "
            + $"expected CRC32C {Py.Repr(expected)}");
    }
}
