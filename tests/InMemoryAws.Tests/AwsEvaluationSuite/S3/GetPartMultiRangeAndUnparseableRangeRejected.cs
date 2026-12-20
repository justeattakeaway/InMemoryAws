// Translated from behavioral/s3/check_get_part_multi_range_and_unparseable_range_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.get-part-multi-range-and-unparseable-range-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetPartMultiRangeAndUnparseableRangeRejected
{
    private const string Check = "get-part-multi-range-and-unparseable-range-rejected";
    private const string Key = "exports/rollup.csv";
    private static readonly byte[] Part = "region,units\nnorth,1400\nsouth,975\neast,1210\nwest,860\n"u8.ToArray();
    private static readonly string BadRange = Outcome("refused", 400, "InvalidArgument", "The requested range is not valid.");

    private static string Outcome(string kind, int status, object? what, string? detail) =>
        $"({Py.Repr(kind)}, {status}, {Py.Repr(what)}, {Py.Repr(detail)})";

    /// <summary>What reading part 1 with Range <paramref name="range"/> gives: the bytes served, or the refusal.</summary>
    private static async Task<string> Read(IAmazonS3 s3, string bucket, string uploadId, string? range)
    {
        (GetPartResponse Response, byte[] Body) served = default;
        var error = await FidelityContext.CaptureError(async () => served = await S3Fidelity.GetPart(s3, bucket, Key, uploadId, 1, range));
        return error is not null
            ? Outcome("refused", (int)error.StatusCode, error.Code, error.Message)
            : Outcome("served", (int)served.Response!.HttpStatusCode, served.Body, served.Response.ContentRange);
    }

    /// <summary>
    /// GetPart serves one byte range, cutting one that runs past the part at its last byte, but
    /// refuses a Range naming two byte ranges or no parseable range with 400 InvalidArgument.
    /// </summary>
    [Test]
    [DisplayName("s3.get-part-multi-range-and-unparseable-range-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-gpmr-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        var uploadId = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = Key })).UploadId;
        await S3Fidelity.UploadPartETag(s3, bucket, Key, uploadId, 1, Part);
        var size = Part.Length;
        const int first = 13;

        var got = await Read(s3, bucket, uploadId, $"bytes={first}-{size + 40}");
        var want = Outcome("served", 206, Part[first..], $"bytes {first}-{size - 1}/{size}");
        Ensure(got == want, $"a single range running past the part answered {got}, expected {want}");
        got = await Read(s3, bucket, uploadId, $"bytes=0-5,{first}-17");
        Ensure(got == BadRange, $"a two-range request answered {got}, expected {BadRange}");
        got = await Read(s3, bucket, uploadId, "bytes=five-ten");
        Ensure(got == BadRange, $"an unparseable range answered {got}, expected {BadRange}");
        got = await Read(s3, bucket, uploadId, null);
        Ensure(
            got == Outcome("served", 200, Part, null),
            $"after the refusals a plain read of the part answered {got}, expected all {size} bytes");
    }
}
