// Translated from behavioral/s3/check_streaming_put_short_chunk_outranks_a_wrong_decoded_length.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.streaming-put-short-chunk-outranks-a-wrong-decoded-length</summary>
[Category("AwsEvaluationSuite")]
public sealed class StreamingPutShortChunkOutranksAWrongDecodedLength
{
    /// <summary>
    /// A decoded length one past the chunk data alone is refused with IncompleteBody, but with an
    /// 8191-byte non-final chunk too the chunk-size refusal InvalidChunkSizeError wins; corrected, the
    /// upload is stored.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/developerguide/sigv4-streaming.html
    /// </summary>
    [Test]
    [DisplayName("s3.streaming-put-short-chunk-outranks-a-wrong-decoded-length")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-chunk-");
        var data = S3StreamPuts.Ramp(11000, 17, 9, 233);

        var (status, raw) = await S3StreamPuts.Put(ctx, bucket, "two-faults.bin", data, "aws-chunked", piece: 8192, declared: data.Length + 1);
        Ensure(
            status == 400
                && S3Fidelity.XmlCodeMessage(raw) == ("IncompleteBody", "You did not provide the number of bytes specified by the Content-Length HTTP header"),
            $"the upload breaking only the decoded length answered {status} {S3StreamPuts.Error(raw)}");
        var missing = await ReadError(s3, bucket);
        Ensure(
            missing == ("NoSuchKey", "The specified key does not exist."),
            $"after the refused decoded-length upload the key reads as {S3Fidelity.Repr(missing)}");

        (status, raw) = await S3StreamPuts.Put(ctx, bucket, "two-faults.bin", data, "aws-chunked", piece: 8191, declared: data.Length + 1);
        Ensure(
            status == 403
                && S3Fidelity.XmlCodeMessage(raw) == ("InvalidChunkSizeError", "Only the last chunk is allowed to have a size less than 8192 bytes"),
            $"the upload breaking chunk size and decoded length answered {status} {S3StreamPuts.Error(raw)}");
        missing = await ReadError(s3, bucket);
        Ensure(
            missing == ("NoSuchKey", "The specified key does not exist."),
            $"after the refused upload the key reads as {S3Fidelity.Repr(missing)}");

        (status, raw) = await S3StreamPuts.Put(ctx, bucket, "two-faults.bin", data, "aws-chunked", piece: 8192);
        Ensure(status == 200, $"the corrected upload answered {status} {S3StreamPuts.Error(raw)}");
        var stored = await S3Fidelity.GetBytes(s3, bucket, "two-faults.bin");
        Ensure(stored.SequenceEqual(data), $"the corrected upload stored {stored.Length} bytes, sent {data.Length}");
    }

    private static Task<(string? Code, string? Message)> ReadError(AmazonS3Client s3, string bucket) =>
        S3Fidelity.ErrorPair(() => s3.GetObjectAsync(bucket, "two-faults.bin"), "the call was expected to be refused but succeeded");
}
