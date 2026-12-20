// Translated from behavioral/s3/check_get_part_with_two_byte_ranges_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.get-part-with-two-byte-ranges-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetPartWithTwoByteRangesRejected
{
    private const string Check = "get-part-with-two-byte-ranges-rejected";

    /// <summary>
    /// GetPart refuses a Range naming two byte ranges with 400 InvalidArgument, while one range of
    /// the same part is served and GetObject answers the identical header with the whole object.
    /// </summary>
    [Test]
    [DisplayName("s3.get-part-with-two-byte-ranges-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-gpmulti-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        const string key = "exports/inventory.csv";
        var content = Encoding.ASCII.GetBytes("sku,qty\n" + string.Concat(Enumerable.Range(0, 60).Select(n => $"item-{n:D4},{n % 17}\n")));
        var uploadId = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = key })).UploadId;
        var etag = await S3Fidelity.UploadPartETag(s3, bucket, key, uploadId, 1, content);
        await S3Fidelity.Complete(s3, bucket, key, uploadId, new PartETag(1, etag));

        var (single, piece) = await S3Fidelity.GetPart(s3, bucket, key, uploadId, 1, "bytes=8-17");
        Ensure(piece.SequenceEqual(content[8..18]), $"the single range read back {Py.Repr(piece)}, expected {Py.Repr(content[8..18])}");
        Ensure(single.ContentRange == $"bytes 8-17/{content.Length}", $"the single range came with ContentRange {Py.Repr(single.ContentRange)}");

        const string two = "bytes=0-3,8-17";
        var (code, message, status) = await S3Fidelity.RefusalWithStatus(
            () => S3Fidelity.GetPart(s3, bucket, key, uploadId, 1, two),
            "expected a refusal, but the call succeeded");
        Ensure(
            (status, code) == (400, "InvalidArgument"),
            $"GetPart with Range {Py.Repr(two)} answered {status} {Py.Repr(code)}, expected 400 InvalidArgument");
        Ensure(message == "The requested range is not valid.", $"the refusal message was {Py.Repr(message)}");

        // The .NET SDK's ByteRange names one range only: set the raw header for the two.
        using var whole = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key, ByteRange = new ByteRange(two) });
        var served = await S3Fidelity.ReadBody(whole);
        Ensure(
            (int)whole.HttpStatusCode == 200,
            $"GetObject with Range {Py.Repr(two)} answered HTTP {(int)whole.HttpStatusCode}");
        Ensure(served.SequenceEqual(content), $"GetObject with two ranges served {served.Length} bytes, expected the whole {content.Length}");
    }
}
