// Translated from behavioral/s3/check_streaming_put_non_final_chunk_under_8192_bytes_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.streaming-put-non-final-chunk-under-8192-bytes-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class StreamingPutNonFinalChunkUnder8192BytesRejected
{
    /// <summary>
    /// A streaming PUT whose first, non-final chunk holds 8191 bytes is refused with
    /// InvalidChunkSizeError and stores nothing; the same bytes cut at 8192 are stored.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/developerguide/sigv4-streaming.html
    /// </summary>
    [Test]
    [DisplayName("s3.streaming-put-non-final-chunk-under-8192-bytes-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-chunk-");
        var data = S3StreamPuts.Ramp(12000, 13, 5, 241);

        var (status, raw) = await S3StreamPuts.Put(ctx, bucket, "short-piece.bin", data, "aws-chunked", piece: 8191);
        Ensure(
            status == 403
                && S3Fidelity.XmlCodeMessage(raw) == ("InvalidChunkSizeError", "Only the last chunk is allowed to have a size less than 8192 bytes"),
            $"a non-final 8191-byte chunk answered {status} {S3StreamPuts.Error(raw)}");
        var missing = await S3Fidelity.ErrorPair(
            () => s3.GetObjectAsync(bucket, "short-piece.bin"),
            "the call was expected to be refused but succeeded");
        Ensure(
            missing == ("NoSuchKey", "The specified key does not exist."),
            $"after the refused upload the key reads as {S3Fidelity.Repr(missing)}");

        (status, raw) = await S3StreamPuts.Put(ctx, bucket, "short-piece.bin", data, "aws-chunked", piece: 8192);
        Ensure(status == 200, $"the same bytes in 8192-byte chunks answered {status} {S3StreamPuts.Error(raw)}");
        var stored = await S3Fidelity.GetBytes(s3, bucket, "short-piece.bin");
        Ensure(stored.SequenceEqual(data), $"the 8192-byte-chunk upload stored {stored.Length} bytes, sent {data.Length}");
    }
}
