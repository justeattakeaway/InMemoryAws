// Translated from behavioral/s3/check_chunked_put_with_a_truncated_streaming_sentinel_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.chunked-put-with-a-truncated-streaming-sentinel-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ChunkedPutWithATruncatedStreamingSentinelRejected
{
    private const string Check = "chunked-put-with-a-truncated-streaming-sentinel-rejected";
    private const string AllowedMessage =
        "x-amz-content-sha256 must be UNSIGNED-PAYLOAD, STREAMING-UNSIGNED-PAYLOAD-TRAILER, " +
        "STREAMING-AWS4-HMAC-SHA256-PAYLOAD, STREAMING-AWS4-HMAC-SHA256-PAYLOAD-TRAILER, " +
        "STREAMING-AWS4-ECDSA-P256-SHA256-PAYLOAD, STREAMING-AWS4-ECDSA-P256-SHA256-PAYLOAD-TRAILER " +
        "or a valid sha256 value.";

    /// <summary>
    /// A signed aws-chunked PUT whose x-amz-content-sha256 is not the STREAMING-AWS4-HMAC-SHA256-PAYLOAD
    /// constant is refused with InvalidArgument and stores nothing; with the constant it stores the bytes.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/developerguide/sigv4-streaming.html
    /// </summary>
    [Test]
    [DisplayName("s3.chunked-put-with-a-truncated-streaming-sentinel-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-strm-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        byte[] data = [.. Enumerable.Range(0, 256 * 300).Select(i => (byte)i)]; // 76800 bytes: two 64 KiB-bounded chunks

        Task<(int Status, byte[] Body)> ChunkedPut(string key, string declared) =>
            S3StreamedPuts.Send(ctx, bucket, key, S3Fidelity.Chunks(data), data.Length, contentSha256: declared, signContentLength: true);

        const string offKey = "streaming/off-sentinel.bin";
        var offValue = S3StreamedPuts.Sentinel[..^"-PAYLOAD".Length];
        var (status, raw) = await ChunkedPut(offKey, offValue);
        Ensure(status == 400, $"a chunked PUT declaring {Py.Repr(offValue)} answered {status}: {S3StreamedPuts.Start(raw, 400)}");
        var refused = S3Fidelity.XmlCodeMessage(raw);
        Ensure(
            refused == ("InvalidArgument", AllowedMessage),
            $"a chunked PUT declaring {Py.Repr(offValue)} was refused with {S3Fidelity.Repr(refused)}");

        var missing = (await S3Fidelity.HeadError(s3, bucket, offKey, "expected a refusal, the call returned a response")).Code;
        Ensure(missing == "404", $"HeadObject of the refused key answered {Py.Repr(missing)}, expected 404");
        var listed = await S3CoreFidelity.ListAllKeys(s3, bucket);
        Ensure(listed.Count == 0, $"the bucket lists {Py.Repr(listed)} after the refused upload");

        // The legal neighbour: the identical body under the documented constant.
        const string okKey = "streaming/sentinel.bin";
        (status, raw) = await ChunkedPut(okKey, S3StreamedPuts.Sentinel);
        Ensure(status == 200, $"the chunked PUT declaring {Py.Repr(S3StreamedPuts.Sentinel)} answered {status}: {S3StreamedPuts.Start(raw, 400)}");
        using var stored = await s3.GetObjectAsync(bucket, okKey);
        var body = await S3Fidelity.ReadBody(stored);
        Ensure(body.AsSpan().SequenceEqual(data), $"the stored object is {body.Length} bytes, not the {data.Length} decoded bytes sent");
        Ensure(stored.ContentLength == data.Length, $"ContentLength is {stored.ContentLength}");
        Ensure(stored.ETag == S3Fidelity.Md5ETag(data), $"ETag {Py.Repr(stored.ETag)} is not the MD5 of the decoded payload");
    }
}
