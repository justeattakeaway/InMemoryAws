// Translated from behavioral/s3/check_put_object_annotation_invalid_utf8_payload_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-object-annotation-invalid-utf8-payload-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutObjectAnnotationInvalidUtf8PayloadRejected
{
    private const string Check = "put-object-annotation-invalid-utf8-payload-rejected";
    private const string Text = "café ☕ menu";
    private const string RefusedMessage = "The request payload contains an unsupported media type.";

    /// <summary>
    /// An annotation payload must be valid UTF-8: a multibyte text payload round-trips byte for
    /// byte, the same bytes cut inside the last character are refused with 415 and stored nowhere.
    /// </summary>
    [Test]
    [DisplayName("s3.put-object-annotation-invalid-utf8-payload-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-ann-utf8-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        const string key = "menus/breakfast.txt";
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "breakfast menu" });

        var good = Encoding.UTF8.GetBytes(Text);
        // Dropping the final byte splits the 3-byte encoding of the last non-ASCII character.
        var cut = Encoding.UTF8.GetBytes("café ☕")[..^1];
        Ensure(good.Length > Text.Length && cut.AsSpan().EndsWith((byte[])[0xe2, 0x98]), $"test data is not multibyte: {Py.Repr(cut)}");

        await S3Fidelity.PutAnnotation(s3, bucket, key, "caption", good);
        var storedBytes = await S3Fidelity.AnnotationPayload(s3, bucket, key, "caption");
        Ensure(storedBytes.SequenceEqual(good), $"a valid UTF-8 payload came back as {Py.Repr(storedBytes)}, expected {Py.Repr(good)}");

        var (code, message, status) = await S3Fidelity.RefusalWithStatus(
            () => S3Fidelity.PutAnnotation(s3, bucket, key, "caption-cut", cut), "S3 accepted a request it should refuse");
        Ensure(
            (code, status) == ("UnsupportedMediaType", 415),
            $"a payload ending in a split UTF-8 sequence answered {Py.Repr(code)} with HTTP {status}, expected UnsupportedMediaType with HTTP 415");
        Ensure(message == RefusedMessage, $"UnsupportedMediaType carried message {Py.Repr(message)}");

        (code, message, _) = await S3Fidelity.RefusalWithStatus(
            () => S3Fidelity.GetAnnotation(s3, bucket, key, "caption-cut"), "S3 accepted a request it should refuse");
        Ensure(
            (code, message) == ("NoSuchAnnotation", "The specified annotation does not exist."),
            $"reading the refused annotation answered {Py.Repr(code)}: {Py.Repr(message)}");

        var names = await S3Fidelity.SortedAnnotationNames(s3, bucket, key);
        Ensure(names.SequenceEqual(["caption"]), $"after the refused write the object lists annotations {Py.Repr(names)}");

        // The refused write to a sibling name leaves the stored annotation intact.
        var againBytes = await S3Fidelity.AnnotationPayload(s3, bucket, key, "caption");
        Ensure(againBytes.SequenceEqual(good), $"the stored annotation changed to {Py.Repr(againBytes)}");
    }
}
