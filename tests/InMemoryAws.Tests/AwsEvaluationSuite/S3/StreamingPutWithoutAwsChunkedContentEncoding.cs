// Translated from behavioral/s3/check_streaming_put_without_aws_chunked_content_encoding.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.streaming-put-without-aws-chunked-content-encoding</summary>
[Category("AwsEvaluationSuite")]
public sealed class StreamingPutWithoutAwsChunkedContentEncoding
{
    /// <summary>
    /// A signed streaming PUT that names no Content-Encoding still stores the decoded bytes;
    /// the same upload sent with Content-Encoding aws-chunked stores the same bytes.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/developerguide/sigv4-streaming.html
    /// </summary>
    [Test]
    [DisplayName("s3.streaming-put-without-aws-chunked-content-encoding")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-chunk-");
        var data = S3StreamPuts.Ramp(9000, 7, 3, 251);

        var (status, raw) = await S3StreamPuts.Put(ctx, bucket, "with-coding.bin", data, "aws-chunked");
        Ensure(status == 200, $"the aws-chunked control upload answered {status}: {S3StreamPuts.Start(raw, 300)}");
        var control = await S3Fidelity.GetBytes(s3, bucket, "with-coding.bin");
        Ensure(control.SequenceEqual(data), "the aws-chunked control object did not read back as sent");

        (status, raw) = await S3StreamPuts.Put(ctx, bucket, "no-coding.bin", data, null);
        Ensure(status == 200, $"a streaming PUT without Content-Encoding answered {status}: {S3StreamPuts.Error(raw)}");
        using var got = await s3.GetObjectAsync(bucket, "no-coding.bin");
        var body = await S3Fidelity.ReadBody(got);
        Ensure(
            body.SequenceEqual(data),
            $"the object stored from a streaming PUT without Content-Encoding is {body.Length} bytes starting {S3StreamPuts.Start(body, 60)}; expected the {data.Length} decoded bytes");
        Ensure(got.ContentLength == data.Length, $"stored length {got.ContentLength}");
        Ensure(got.Headers.ContentEncoding is null, $"stored Content-Encoding {Py.Repr(got.Headers.ContentEncoding)}");
    }
}
