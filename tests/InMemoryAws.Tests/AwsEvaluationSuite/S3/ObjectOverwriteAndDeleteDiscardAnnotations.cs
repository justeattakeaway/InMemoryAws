// Translated from behavioral/s3/check_object_overwrite_and_delete_discard_annotations.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.object-overwrite-and-delete-discard-annotations</summary>
[Category("AwsEvaluationSuite")]
public sealed class ObjectOverwriteAndDeleteDiscardAnnotations
{
    private const string Check = "object-overwrite-and-delete-discard-annotations";
    private const string Refused = "S3 answered a request it should refuse";
    private static readonly (string? Code, string? Message) NoKey = ("NoSuchKey", "The specified key does not exist.");
    private static readonly (string? Code, string? Message) NoAnnotation = ("NoSuchAnnotation", "The specified annotation does not exist.");

    /// <summary>
    /// Annotations belong to the object they were written on: in an unversioned bucket a new
    /// PutObject on the key starts with none, and once the key is deleted its annotations are gone too.
    /// </summary>
    [Test]
    [DisplayName("s3.object-overwrite-and-delete-discard-annotations")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-ann-ovw-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        const string key = "inbox/scan-0001.txt";
        var first = await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "first scan" });
        foreach (var (name, payload) in new[] { ("ocr", "first scan text"u8.ToArray()), ("pages", "1"u8.ToArray()) })
        {
            await S3Fidelity.PutAnnotation(s3, bucket, key, name, payload);
        }

        var before = await S3Fidelity.AllAnnotationNames(s3, bucket, key);
        Ensure(before.SequenceEqual(["ocr", "pages"]), $"the first object lists annotations {Py.Repr(before)}");

        var second = await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "second scan, rescanned" });
        Ensure(second.ETag != first.ETag, $"the overwrite kept ETag {Py.Repr(first.ETag)}");
        var body = await S3Fidelity.GetBytes(s3, bucket, key);
        Ensure(body.SequenceEqual("second scan, rescanned"u8.ToArray()), $"the key serves {Py.Repr(body)} after the overwrite");

        var after = await S3Fidelity.AllAnnotationNames(s3, bucket, key);
        Ensure(after.Count == 0, $"the overwritten object still lists annotations {Py.Repr(after)}");
        var (code, message) = await S3Fidelity.ErrorPair(() => S3Fidelity.GetAnnotation(s3, bucket, key, "ocr"), Refused);
        Ensure((code, message) == NoAnnotation, $"reading an annotation of the replaced object answered {Py.Repr(code)}: {Py.Repr(message)}");

        // The new object takes annotations of its own.
        await S3Fidelity.PutAnnotation(s3, bucket, key, "ocr", "second scan text"u8.ToArray());
        var fresh = await S3Fidelity.AnnotationPayload(s3, bucket, key, "ocr");
        Ensure(fresh.SequenceEqual("second scan text"u8.ToArray()), $"the new object's annotation reads {Py.Repr(fresh)}");

        await s3.DeleteObjectAsync(bucket, key);
        (code, message) = await S3Fidelity.ErrorPair(() => S3Fidelity.ListAnnotations(s3, bucket, key), Refused);
        Ensure((code, message) == NoKey, $"listing annotations of the deleted key answered {Py.Repr(code)}: {Py.Repr(message)}");
        (code, message) = await S3Fidelity.ErrorPair(() => S3Fidelity.PutAnnotation(s3, bucket, key, "ocr", "late"u8.ToArray()), Refused);
        Ensure((code, message) == NoKey, $"annotating the deleted key answered {Py.Repr(code)}: {Py.Repr(message)}");

        // Re-creating the key yields an object with no annotations carried over.
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "third scan" });
        var reborn = await S3Fidelity.AllAnnotationNames(s3, bucket, key);
        Ensure(reborn.Count == 0, $"the re-created key lists annotations {Py.Repr(reborn)}");
    }
}
