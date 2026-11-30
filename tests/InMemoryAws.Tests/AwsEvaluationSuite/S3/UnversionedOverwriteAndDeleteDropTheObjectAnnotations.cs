// Translated from behavioral/s3/check_unversioned_overwrite_and_delete_drop_the_object_annotations.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.unversioned-overwrite-and-delete-drop-the-object-annotations</summary>
[Category("AwsEvaluationSuite")]
public sealed class UnversionedOverwriteAndDeleteDropTheObjectAnnotations
{
    private const string Check = "unversioned-overwrite-and-delete-drop-the-object-annotations";
    private const string Refused = "expected the call to be refused, but it succeeded";
    private static readonly (string? Code, string? Message) AnnotationMissing = ("NoSuchAnnotation", "The specified annotation does not exist.");

    /// <summary>
    /// In an unversioned bucket annotations belong to the object, not the key: writing them leaves
    /// the object's ETag alone, and an overwrite or a delete then re-put of the key starts with none.
    /// </summary>
    [Test]
    [DisplayName("s3.unversioned-overwrite-and-delete-drop-the-object-annotations")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-annplain-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        const string overKey = "catalog/item-17.json";
        const string goneKey = "catalog/item-18.json";

        var first = await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = overKey, ContentBody = "{\"sku\":17,\"rev\":1}" });
        foreach (var (name, payload) in new[] { ("reviewer", "ops"u8.ToArray()), ("stage", "draft"u8.ToArray()) })
        {
            await S3Fidelity.PutAnnotation(s3, bucket, overKey, name, payload);
        }

        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = goneKey, ContentBody = "{\"sku\":18,\"rev\":1}" });
        await S3Fidelity.PutAnnotation(s3, bucket, goneKey, "reviewer", "ops"u8.ToArray());

        var head = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = overKey });
        Ensure(head.ETag == first.ETag, "writing annotations changed the object's ETag");
        var listed = await S3Fidelity.AllAnnotationNames(s3, bucket, overKey);
        Ensure(listed.SequenceEqual(["reviewer", "stage"]), $"the annotated object lists {Py.Repr(listed)}");
        var control = await S3Fidelity.AllAnnotationNames(s3, bucket, goneKey);
        Ensure(control.SequenceEqual(["reviewer"]), $"the second annotated object lists {Py.Repr(control)}");

        // An overwrite replaces the object; the new one carries no annotations.
        var second = await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = overKey, ContentBody = "{\"sku\":17,\"rev\":2}" });
        Ensure(second.ETag != first.ETag, "the overwrite kept the first object's ETag");
        var after = await S3Fidelity.AllAnnotationNames(s3, bucket, overKey);
        Ensure(after.Count == 0, $"the overwritten object still lists annotations {Py.Repr(after)}");
        var got = await S3Fidelity.ErrorPair(() => S3Fidelity.GetAnnotation(s3, bucket, overKey, "stage"), Refused);
        Ensure(got == AnnotationMissing, $"reading an annotation off the overwritten object gave {S3Fidelity.Repr(got)}");

        // A delete then a re-put of the key: the annotation went with the deleted object.
        await s3.DeleteObjectAsync(bucket, goneKey);
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = goneKey, ContentBody = "{\"sku\":18,\"rev\":2}" });
        var again = await S3Fidelity.AllAnnotationNames(s3, bucket, goneKey);
        Ensure(again.Count == 0, $"the re-put object inherited annotations {Py.Repr(again)}");
        got = await S3Fidelity.ErrorPair(() => S3Fidelity.GetAnnotation(s3, bucket, goneKey, "reviewer"), Refused);
        Ensure(got == AnnotationMissing, $"reading the deleted object's annotation gave {S3Fidelity.Repr(got)}");

        // The new object still takes annotations of its own.
        await S3Fidelity.PutAnnotation(s3, bucket, overKey, "stage", "final"u8.ToArray());
        var fresh = await S3Fidelity.AnnotationPayload(s3, bucket, overKey, "stage");
        Ensure(fresh.SequenceEqual("final"u8.ToArray()), "the overwritten object's own annotation did not read back as 'final'");
    }
}
