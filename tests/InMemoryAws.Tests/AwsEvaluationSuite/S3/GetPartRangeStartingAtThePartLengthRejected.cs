// Translated from behavioral/s3/check_get_part_range_starting_at_the_part_length_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.get-part-range-starting-at-the-part-length-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetPartRangeStartingAtThePartLengthRejected
{
    private const string Check = "get-part-range-starting-at-the-part-length-rejected";
    private const int FirstLen = 5 * 1024 * 1024;

    /// <summary>
    /// GetPart measures Range against the part alone: a range starting at the part's length is
    /// refused with 416 InvalidRange, though that offset is a readable byte of the completed object.
    /// </summary>
    [Test]
    [DisplayName("s3.get-part-range-starting-at-the-part-length-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-gpstart-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        const string key = "ledger/2024/archive.dat";
        var first = Enumerable.Range(0, FirstLen).Select(n => (byte)((n * 13 + 5) % 256)).ToArray();
        var second = System.Text.Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("tail segment of the archive\n", 40)));
        var uploadId = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = key })).UploadId;
        var etags = new List<string>();
        foreach (var (number, chunk) in new[] { (1, first), (2, second) })
        {
            etags.Add(await S3Fidelity.UploadPartETag(s3, bucket, key, uploadId, number, chunk));
        }

        await S3Fidelity.Complete(s3, bucket, key, uploadId, [.. etags.Select((e, i) => new PartETag(i + 1, e))]);

        var (last, lastBody) = await S3Fidelity.GetPart(s3, bucket, key, uploadId, 1, $"bytes={FirstLen - 1}-");
        Ensure(lastBody.SequenceEqual(first[^1..]), $"the part's final byte read back as {Py.Repr(lastBody)}");
        var wantRange = $"bytes {FirstLen - 1}-{FirstLen - 1}/{FirstLen}";
        Ensure(last.ContentRange == wantRange, $"the part's final byte came with ContentRange {Py.Repr(last.ContentRange)}, expected {Py.Repr(wantRange)}");

        var refused = await S3Fidelity.RefusalWithStatus(
            () => S3Fidelity.GetPart(s3, bucket, key, uploadId, 1, $"bytes={FirstLen}-"),
            "the call was expected to be refused but answered");
        Ensure(
            (refused.Status, refused.Code) == (416, "InvalidRange"),
            $"a range starting at the part length answered {refused.Status} {Py.Repr(refused.Code)}, expected 416 InvalidRange");
        Ensure(refused.Message == "The requested range is not satisfiable", $"the InvalidRange message was {Py.Repr(refused.Message)}");

        using (var whole = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key, ByteRange = new ByteRange(FirstLen, FirstLen + 9) }))
        {
            var spill = await S3Fidelity.ReadBody(whole);
            Ensure(spill.SequenceEqual(second[..10]), $"the object byte at that offset read {Py.Repr(spill)}, expected the second part's {Py.Repr(second[..10])}");
        }

        var size = (await s3.GetObjectMetadataAsync(bucket, key)).ContentLength;
        Ensure(size == FirstLen + second.Length, $"the object is {size} bytes after the refused read, expected {FirstLen + second.Length}");
    }
}
