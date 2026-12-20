// Translated from behavioral/s3/check_get_part_suffix_and_overlong_ranges_stop_at_the_part_boundary.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.get-part-suffix-and-overlong-ranges-stop-at-the-part-boundary</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetPartSuffixAndOverlongRangesStopAtThePartBoundary
{
    private const string Check = "get-part-suffix-and-overlong-ranges-stop-at-the-part-boundary";
    private const int HeadPart = 5 * 1024 * 1024;

    private static async Task<(byte[] Body, string? ContentRange)> RangedPart(IAmazonS3 s3, string bucket, string key, string uploadId, int number, string spec)
    {
        var (response, body) = await S3Fidelity.GetPart(s3, bucket, key, uploadId, number, spec);
        return (body, response.ContentRange);
    }

    private static string Head24(byte[] data) => Py.Repr(data[..Math.Min(24, data.Length)]);

    /// <summary>
    /// GetPart resolves a suffix range and a range running past the part's end within that part,
    /// never reaching into the next part, while GetObject's same range continues into it.
    /// </summary>
    [Test]
    [DisplayName("s3.get-part-suffix-and-overlong-ranges-stop-at-the-part-boundary")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-gpclamp-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        const string key = "media/segment-set.bin";
        var head = Enumerable.Range(0, HeadPart).Select(i => (byte)((i * 31 + 11) % 256)).ToArray();
        byte[] rest = [.. "closing-segment:"u8, .. Enumerable.Repeat(Enumerable.Range(0, 64).Select(b => (byte)b), 8).SelectMany(b => b)];
        var uploadId = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = key })).UploadId;
        var tagsOut = new List<string>();
        foreach (var (n, b) in new[] { (1, head), (2, rest) })
        {
            tagsOut.Add(await S3Fidelity.UploadPartETag(s3, bucket, key, uploadId, n, b));
        }

        await S3Fidelity.Complete(s3, bucket, key, uploadId, new PartETag(1, tagsOut[0]), new PartETag(2, tagsOut[1]));

        var (body, crange) = await RangedPart(s3, bucket, key, uploadId, 1, "bytes=-16");
        Ensure(body.SequenceEqual(head[^16..]), $"suffix bytes=-16 of part 1 returned {Py.Repr(body)}, expected {Py.Repr(head[^16..])}");
        var want = $"bytes {HeadPart - 16}-{HeadPart - 1}/{HeadPart}";
        Ensure(crange == want, $"suffix range ContentRange {Py.Repr(crange)}, expected {Py.Repr(want)}");

        var overlong = $"bytes={HeadPart - 6}-{HeadPart + 99}";
        (body, crange) = await RangedPart(s3, bucket, key, uploadId, 1, overlong);
        Ensure(body.SequenceEqual(head[^6..]), $"{overlong} on part 1 returned {body.Length} bytes {Head24(body)}, expected only its last 6");
        want = $"bytes {HeadPart - 6}-{HeadPart - 1}/{HeadPart}";
        Ensure(crange == want, $"overlong range ContentRange {Py.Repr(crange)}, expected {Py.Repr(want)}");

        (body, crange) = await RangedPart(s3, bucket, key, uploadId, 2, $"bytes=-{rest.Length - 4}");
        Ensure(body.SequenceEqual(rest[4..]), $"suffix range on part 2 returned {Head24(body)}..., expected {Py.Repr(rest[4..24])}...");
        want = $"bytes 4-{rest.Length - 1}/{rest.Length}";
        Ensure(crange == want, $"part 2 suffix ContentRange {Py.Repr(crange)}, expected {Py.Repr(want)}");

        using var obj = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key, ByteRange = new ByteRange(HeadPart - 6, HeadPart + 99) });
        var across = await S3Fidelity.ReadBody(obj);
        var total = HeadPart + rest.Length;
        Ensure(
            across.SequenceEqual([.. head[^6..], .. rest[..100]]),
            $"GetObject {overlong} returned {across.Length} bytes, expected 6 of part 1 and 100 of part 2");
        want = $"bytes {HeadPart - 6}-{HeadPart + 99}/{total}";
        Ensure(obj.ContentRange == want, $"GetObject ContentRange {Py.Repr(obj.ContentRange)}, expected {Py.Repr(want)}");
    }
}
