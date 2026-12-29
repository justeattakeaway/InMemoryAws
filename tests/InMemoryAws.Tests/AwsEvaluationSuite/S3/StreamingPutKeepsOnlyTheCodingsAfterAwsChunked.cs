// Translated from behavioral/s3/check_streaming_put_keeps_only_the_codings_after_aws_chunked.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.streaming-put-keeps-only-the-codings-after-aws-chunked</summary>
[Category("AwsEvaluationSuite")]
public sealed class StreamingPutKeepsOnlyTheCodingsAfterAwsChunked
{
    /// <summary>
    /// A streaming PUT sent with Content-Encoding aws-chunked,gzip is stored with gzip alone and
    /// its gzip bytes unchanged; one sent with aws-chunked alone is stored with no Content-Encoding.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/developerguide/sigv4-streaming.html
    /// </summary>
    [Test]
    [DisplayName("s3.streaming-put-keeps-only-the-codings-after-aws-chunked")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-chunk-");
        var text = Encoding.ASCII.GetBytes(string.Concat(Enumerable.Range(0, 800).Select(
            i => Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(i.ToString(CultureInfo.InvariantCulture)))) + "\n")));
        var packed = Gzip(text);
        Ensure(packed.Length > 8192, $"the gzip body is {packed.Length} bytes; it must span two chunks");

        var (status, raw) = await S3StreamPuts.Put(ctx, bucket, "packed.txt.gz", packed, "aws-chunked,gzip");
        Ensure(status == 200, $"the aws-chunked,gzip upload answered {status} {S3StreamPuts.Error(raw)}");
        var head = await s3.GetObjectMetadataAsync(bucket, "packed.txt.gz");
        Ensure(
            head.Headers.ContentEncoding == "gzip",
            $"the aws-chunked,gzip object is stored with Content-Encoding {Py.Repr(head.Headers.ContentEncoding)}");
        Ensure(head.ContentLength == packed.Length, $"stored length {head.ContentLength}, the gzip body is {packed.Length} bytes");
        var stored = await S3Fidelity.GetBytes(s3, bucket, "packed.txt.gz");
        Ensure(stored.SequenceEqual(packed), "the stored bytes differ from the gzip body that was sent");
        Ensure(Gunzip(stored).SequenceEqual(text), "the stored gzip body does not inflate to the document");

        (status, raw) = await S3StreamPuts.Put(ctx, bucket, "plain.txt", text, "aws-chunked");
        Ensure(status == 200, $"the aws-chunked upload answered {status} {S3StreamPuts.Error(raw)}");
        var plain = await s3.GetObjectMetadataAsync(bucket, "plain.txt");
        Ensure(
            plain.Headers.ContentEncoding is null,
            $"an aws-chunked-only object is stored with Content-Encoding {Py.Repr(plain.Headers.ContentEncoding)}");
        Ensure(plain.ContentLength == text.Length, $"stored length {plain.ContentLength}");
    }

    private static byte[] Gzip(byte[] data)
    {
        using var packed = new MemoryStream();
        using (var gzip = new GZipStream(packed, CompressionLevel.SmallestSize))
        {
            gzip.Write(data);
        }

        return packed.ToArray();
    }

    private static byte[] Gunzip(byte[] packed)
    {
        using var gzip = new GZipStream(new MemoryStream(packed), CompressionMode.Decompress);
        using var data = new MemoryStream();
        gzip.CopyTo(data);
        return data.ToArray();
    }
}
