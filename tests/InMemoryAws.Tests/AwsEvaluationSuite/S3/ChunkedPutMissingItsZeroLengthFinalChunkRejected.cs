// Translated from behavioral/s3/check_chunked_put_missing_its_zero_length_final_chunk_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.chunked-put-missing-its-zero-length-final-chunk-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ChunkedPutMissingItsZeroLengthFinalChunkRejected
{
    private const string Check = "chunked-put-missing-its-zero-length-final-chunk-rejected";

    /// <summary>
    /// A signed aws-chunked PutObject body must end with a chunk of 0 bytes of data: the same
    /// stream cut after its last data chunk is refused and stores nothing, and with the closing chunk
    /// it stores exactly the decoded bytes.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/developerguide/sigv4-streaming.html
    /// </summary>
    [Test]
    [DisplayName("s3.chunked-put-missing-its-zero-length-final-chunk-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-chunk-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        var data = S3Fidelity.RepeatText("abcdefghijklmnopqrstuvwxyz", 40);

        const string cutKey = "stream/without-closing-chunk.bin";
        var (status, raw) = await S3StreamedPuts.Send(ctx, bucket, cutKey, [data], data.Length, closeStream: false);
        var (code, message) = S3Fidelity.XmlCodeMessage(raw);
        Ensure(
            (status, code, message) == (400, "IncompleteBody", "The request body terminated unexpectedly"),
            $"a chunked body with no zero-length final chunk must be refused; got status {status}, " +
            $"code {Py.Repr(code)}, message {Py.Repr(message)}");
        var absent = await S3Fidelity.HeadError(s3, bucket, cutKey, "expected a refusal, the call succeeded");
        Ensure(absent == ("404", "Not Found"), $"the refused stream must leave no object behind; HeadObject answered {S3Fidelity.Repr(absent)}");

        const string wholeKey = "stream/with-closing-chunk.bin";
        (status, raw) = await S3StreamedPuts.Send(ctx, bucket, wholeKey, [data], data.Length);
        Ensure(status == 200, $"the same stream closed by its 0-byte chunk must be stored; got {status}: {S3StreamedPuts.Start(raw, 300)}");
        using var stored = await s3.GetObjectAsync(bucket, wholeKey);
        var body = await S3Fidelity.ReadBody(stored);
        Ensure(
            body.AsSpan().SequenceEqual(data),
            $"stored {body.Length} bytes {S3StreamedPuts.Start(body, 40)}..., expected the {data.Length} decoded bytes");
        Ensure(stored.ContentLength == data.Length, $"stored ContentLength {stored.ContentLength} != decoded length {data.Length}");
        Ensure(stored.ETag == S3Fidelity.Md5ETag(data), $"stored ETag {Py.Repr(stored.ETag)} is not the MD5 of the decoded bytes");
    }
}
