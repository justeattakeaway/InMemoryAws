// Translated from behavioral/s3/check_chunked_put_decoded_length_past_the_streamed_bytes_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Globalization;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.chunked-put-decoded-length-past-the-streamed-bytes-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ChunkedPutDecodedLengthPastTheStreamedBytesRejected
{
    private const string Check = "chunked-put-decoded-length-past-the-streamed-bytes-rejected";

    /// <summary>
    /// A signed aws-chunked PutObject whose x-amz-decoded-content-length names one byte more than
    /// its chunks carry is refused and stores nothing; the same chunks declared at their true length
    /// are stored byte for byte.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/developerguide/sigv4-streaming.html
    /// </summary>
    [Test]
    [DisplayName("s3.chunked-put-decoded-length-past-the-streamed-bytes-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-chunk-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        var data = S3Fidelity.RepeatText("0123456789abcdef", 64);

        const string longKey = "stream/declared-one-byte-long.bin";
        var (status, raw) = await S3StreamedPuts.Send(ctx, bucket, longKey, [data], data.Length + 1);
        var (code, message) = S3Fidelity.XmlCodeMessage(raw);
        Ensure(
            (status, code, message) == (400, "IncompleteBody", "You did not provide the number of bytes specified by the Content-Length HTTP header"),
            $"a decoded length past the streamed bytes must be refused; got status {status}, " +
            $"code {Py.Repr(code)}, message {Py.Repr(message)}");
        var fields = S3Fidelity.XmlFields(raw)!;
        var counts = (fields.GetValueOrDefault("NumberBytesExpected"), fields.GetValueOrDefault("NumberBytesProvided"));
        Ensure(
            counts == ((data.Length + 1).ToString(CultureInfo.InvariantCulture), data.Length.ToString(CultureInfo.InvariantCulture)),
            "the refusal must name the declared and the streamed byte counts " +
            $"({data.Length + 1}, {data.Length}); got {Py.Repr(counts)}");
        var absent = await S3Fidelity.HeadError(s3, bucket, longKey, "expected a refusal, the call succeeded");
        Ensure(absent == ("404", "Not Found"), $"the refused stream must leave no object behind; HeadObject answered {S3Fidelity.Repr(absent)}");

        const string trueKey = "stream/declared-at-its-length.bin";
        (status, raw) = await S3StreamedPuts.Send(ctx, bucket, trueKey, [data], data.Length);
        Ensure(status == 200, $"the same chunks at their true decoded length must be stored; got {status}: {S3StreamedPuts.Start(raw, 300)}");
        using var stored = await s3.GetObjectAsync(bucket, trueKey);
        var body = await S3Fidelity.ReadBody(stored);
        Ensure(
            body.AsSpan().SequenceEqual(data),
            $"stored {body.Length} bytes {S3StreamedPuts.Start(body, 40)}..., expected the {data.Length} streamed bytes");
        Ensure(stored.ETag == S3Fidelity.Md5ETag(data), $"stored ETag {Py.Repr(stored.ETag)} is not the MD5 of the streamed bytes");
    }
}
