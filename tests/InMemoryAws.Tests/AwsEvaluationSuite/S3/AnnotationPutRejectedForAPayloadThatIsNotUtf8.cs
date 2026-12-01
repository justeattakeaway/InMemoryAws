// Translated from behavioral/s3/check_annotation_put_rejected_for_a_payload_that_is_not_utf8.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.annotation-put-rejected-for-a-payload-that-is-not-utf8</summary>
[Category("AwsEvaluationSuite")]
public sealed class AnnotationPutRejectedForAPayloadThatIsNotUtf8
{
    /// <summary>
    /// An annotation payload must be UTF-8 text: bytes that do not decode are refused with HTTP 415
    /// and store nothing, while multi-byte UTF-8 under the same name is stored byte for byte.
    /// </summary>
    [Test]
    [DisplayName("s3.annotation-put-rejected-for-a-payload-that-is-not-utf8")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-annutf-");

        const string key = "photos/harbour.jpg";
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream([0xff, 0xd8, 0xff, 0xe0, .. " image bytes"u8.ToArray()]) });

        // 0xC3 opens a two-byte sequence that 0x28 cannot continue, so this never decodes as UTF-8.
        byte[] broken = [.. "caption: "u8.ToArray(), 0xc3, 0x28, .. " harbour at dusk"u8.ToArray()];
        var got = await S3Fidelity.RefusalWithStatus(() => S3Fidelity.PutAnnotation(s3, bucket, key, "caption", broken));
        var answer = (got.Status, got.Code, got.Message);
        Ensure(
            answer == (415, "UnsupportedMediaType", "The request payload contains an unsupported media type."),
            $"a payload of invalid UTF-8 was answered ({got.Status}, {Py.Repr(got.Code)}, {Py.Repr(got.Message)}), expected HTTP 415 UnsupportedMediaType");

        var absent = await FidelityContext.CaptureError(() => S3Fidelity.GetAnnotation(s3, bucket, key, "caption"));
        List<string?> absentPair = absent is null ? [] : [absent.Code, absent.Message];
        Ensure(
            absentPair.SequenceEqual(["NoSuchAnnotation", "The specified annotation does not exist."]),
            $"reading the refused annotation gave {Py.Repr(absentPair)}");

        var text = System.Text.Encoding.UTF8.GetBytes("caption: café au port, 港の夕暮れ ☕");
        await S3Fidelity.PutAnnotation(s3, bucket, key, "caption", text);
        var body = await S3Fidelity.AnnotationPayload(s3, bucket, key, "caption");
        Ensure(body.SequenceEqual(text), $"the UTF-8 caption returned {Py.Repr(body)}, expected {Py.Repr(text)}");
    }
}
