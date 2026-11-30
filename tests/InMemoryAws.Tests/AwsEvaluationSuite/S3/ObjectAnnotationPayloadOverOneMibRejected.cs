// Translated from behavioral/s3/check_object_annotation_payload_over_one_mib_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using System.Security.Cryptography;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.object-annotation-payload-over-one-mib-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ObjectAnnotationPayloadOverOneMibRejected
{
    private const string Check = "object-annotation-payload-over-one-mib-rejected";
    private const int OneMib = 1024 * 1024;
    private static readonly (string? Code, string? Message) OversizeRefused = ("EntityTooLarge", "Your proposed upload exceeds the maximum allowed size");
    private static readonly (string? Code, string? Message) MissingNote = ("NoSuchAnnotation", "The specified annotation does not exist.");

    /// <summary>
    /// An annotation payload of exactly 1 MiB is stored and read back byte for byte, one byte more is
    /// refused with EntityTooLarge, and the refusal leaves the stored payload and the name set unchanged.
    /// </summary>
    [Test]
    [DisplayName("s3.object-annotation-payload-over-one-mib-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-annsize-", tags: [new Tag { Key = "sim2real", Value = Check }]);

        const string key = "scans/page-0001.tif";
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream("II*\0scan"u8.ToArray()) });

        var atLimit = TextOf(OneMib, "limit");
        await S3Fidelity.PutAnnotation(s3, bucket, key, "ocr-text", atLimit);
        var stored = await S3Fidelity.AnnotationPayload(s3, bucket, key, "ocr-text");
        Ensure(stored.Length == OneMib, $"1 MiB payload read back as {stored.Length} bytes");
        Ensure(SHA256.HashData(stored).SequenceEqual(SHA256.HashData(atLimit)), "1 MiB payload read back with different content than was written");

        var over = TextOf(OneMib + 1, "over");
        var fresh = await S3Fidelity.ErrorPair(() => S3Fidelity.PutAnnotation(s3, bucket, key, "ocr-text-full", over), "the call was expected to be refused but succeeded");
        Ensure(fresh == OversizeRefused, $"1 MiB + 1 byte on a new name: expected {S3Fidelity.Repr(OversizeRefused)}, got {S3Fidelity.Repr(fresh)}");
        var missing = await S3Fidelity.ErrorPair(() => S3Fidelity.GetAnnotation(s3, bucket, key, "ocr-text-full"), "the call was expected to be refused but succeeded");
        Ensure(missing == MissingNote, $"oversized annotation must not exist: expected {S3Fidelity.Repr(MissingNote)}, got {S3Fidelity.Repr(missing)}");

        var replace = await S3Fidelity.ErrorPair(() => S3Fidelity.PutAnnotation(s3, bucket, key, "ocr-text", over), "the call was expected to be refused but succeeded");
        Ensure(replace == OversizeRefused, $"1 MiB + 1 byte over an existing name: expected {S3Fidelity.Repr(OversizeRefused)}, got {S3Fidelity.Repr(replace)}");
        var again = await S3Fidelity.AnnotationPayload(s3, bucket, key, "ocr-text");
        Ensure(SHA256.HashData(again).SequenceEqual(SHA256.HashData(atLimit)), $"refused overwrite altered the stored payload (now {again.Length} bytes)");

        var names = await S3Fidelity.SortedAnnotationNames(s3, bucket, key);
        Ensure(names.SequenceEqual(["ocr-text"]), $"object annotations after the refusals were {Py.Repr(names)}, expected ['ocr-text']");
    }

    /// <summary><c>_text_of(size, seed)</c>: ASCII bytes of exactly <paramref name="size"/>, varied per position.</summary>
    private static byte[] TextOf(int size, string seed)
    {
        var output = new System.Text.StringBuilder();
        for (var counter = 0; output.Length < size; counter++)
        {
            output.Append(Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture, $"{seed}:{counter}")))));
        }

        return System.Text.Encoding.ASCII.GetBytes(output.ToString(0, size));
    }
}
