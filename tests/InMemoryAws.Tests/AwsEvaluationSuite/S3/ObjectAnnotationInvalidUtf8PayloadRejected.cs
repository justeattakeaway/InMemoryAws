// Translated from behavioral/s3/check_object_annotation_invalid_utf8_payload_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.object-annotation-invalid-utf8-payload-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ObjectAnnotationInvalidUtf8PayloadRejected
{
    private const string Check = "object-annotation-invalid-utf8-payload-rejected";

    /// <summary>Valid UTF-8 spanning one-, two-, three- and four-byte sequences.</summary>
    private static readonly byte[] Multibyte = System.Text.Encoding.UTF8.GetBytes("café ☕ 日本 \U0001F4C4");

    /// <summary>A two-byte lead followed by an ASCII byte instead of a continuation byte: not UTF-8.</summary>
    private static readonly byte[] Broken = [.. "label:"u8.ToArray(), 0xc3, 0x28];

    private static readonly (string? Code, string? Message) NotUtf8 = ("UnsupportedMediaType", "The request payload contains an unsupported media type.");
    private static readonly (string? Code, string? Message) MissingNote = ("NoSuchAnnotation", "The specified annotation does not exist.");

    /// <summary>
    /// An annotation payload that is not valid UTF-8 is refused with 415 UnsupportedMediaType and not
    /// stored, while multi-byte UTF-8 and the Base64 form of the refused bytes are stored byte for byte.
    /// </summary>
    [Test]
    [DisplayName("s3.object-annotation-invalid-utf8-payload-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-annutf-", tags: [new Tag { Key = "sim2real", Value = Check }]);

        const string key = "photos/harbour.jpg";
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream([0xff, 0xd8, 0xff, 0xe0, .. "jpeg"u8.ToArray()]) });

        await S3Fidelity.PutAnnotation(s3, bucket, key, "caption", Multibyte);
        var caption = await S3Fidelity.AnnotationPayload(s3, bucket, key, "caption");
        Ensure(caption.SequenceEqual(Multibyte), $"multi-byte UTF-8 payload read back as {Py.Repr(caption)}, expected {Py.Repr(Multibyte)}");

        var error = await FidelityContext.CaptureError(() => S3Fidelity.PutAnnotation(s3, bucket, key, "label", Broken))
            ?? throw Fail("a payload with an invalid UTF-8 sequence was accepted");
        var got = (error.Code, error.Message);
        Ensure(got == NotUtf8, $"invalid UTF-8 payload: expected {S3Fidelity.Repr(NotUtf8)}, got {S3Fidelity.Repr(got)}");
        Ensure((int)error.StatusCode == 415, $"invalid UTF-8 payload answered HTTP {(int)error.StatusCode}, expected 415");

        var missing = await S3Fidelity.ErrorPair(() => S3Fidelity.GetAnnotation(s3, bucket, key, "label"), "the call was expected to be refused but succeeded");
        Ensure(missing == MissingNote, $"refused annotation must not exist: expected {S3Fidelity.Repr(MissingNote)}, got {S3Fidelity.Repr(missing)}");

        var overExisting = await S3Fidelity.ErrorPair(() => S3Fidelity.PutAnnotation(s3, bucket, key, "caption", Broken), "the call was expected to be refused but succeeded");
        Ensure(overExisting == NotUtf8, $"invalid UTF-8 over an existing name: expected {S3Fidelity.Repr(NotUtf8)}, got {S3Fidelity.Repr(overExisting)}");
        Ensure((await S3Fidelity.AnnotationPayload(s3, bucket, key, "caption")).SequenceEqual(Multibyte), "refused overwrite altered the stored caption");

        var encoded = System.Text.Encoding.ASCII.GetBytes(Convert.ToBase64String(Broken));
        await S3Fidelity.PutAnnotation(s3, bucket, key, "label", encoded);
        var label = await S3Fidelity.AnnotationPayload(s3, bucket, key, "label");
        Ensure(
            Convert.FromBase64String(System.Text.Encoding.ASCII.GetString(label)).SequenceEqual(Broken),
            $"Base64 payload read back as {Py.Repr(label)}, expected {Py.Repr(encoded)}");

        var names = await S3Fidelity.SortedAnnotationNames(s3, bucket, key);
        Ensure(names.SequenceEqual(["caption", "label"]), $"object annotations were {Py.Repr(names)}, expected ['caption', 'label']");
    }
}
