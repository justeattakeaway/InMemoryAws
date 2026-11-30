// Translated from behavioral/s3/check_copy_object_in_place_exclude_directive_strips_the_objects_own_annotations.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.copy-object-in-place-exclude-directive-strips-the-objects-own-annotations</summary>
[Category("AwsEvaluationSuite")]
public sealed class CopyObjectInPlaceExcludeDirectiveStripsTheObjectsOwnAnnotations
{
    private const string Check = "copy-object-in-place-exclude-directive-strips-the-objects-own-annotations";
    private const string Key = "reports/quarter.csv";
    private static readonly byte[] Body = "region,total\nwest,40\n"u8.ToArray();

    /// <summary>
    /// Copying an object onto itself keeps its annotations by default, while the same in-place
    /// copy with AnnotationDirective=EXCLUDE leaves the rewritten object with none and its body intact.
    /// </summary>
    [Test]
    [DisplayName("s3.copy-object-in-place-exclude-directive-strips-the-objects-own-annotations")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-anninpl-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        var put = new PutObjectRequest { BucketName = bucket, Key = Key, InputStream = new MemoryStream(Body) };
        put.Metadata["revision"] = "1";
        await s3.PutObjectAsync(put);
        await S3Fidelity.PutAnnotation(s3, bucket, Key, "owner", "finance team"u8.ToArray());
        await S3Fidelity.PutAnnotation(s3, bucket, Key, "retention", "seven years"u8.ToArray());

        // Control: an in-place copy (a metadata change) with the default directive.
        await s3.CopyObjectAsync(InPlace(bucket, "2", null));
        var head = await s3.GetObjectMetadataAsync(bucket, Key);
        Ensure(Py.Equal(Metadata(head), new Dictionary<string, string> { ["revision"] = "2" }), $"the in-place copy did not replace the metadata: {Py.Repr(Metadata(head))}");
        var kept = await S3Fidelity.AllAnnotationNames(s3, bucket, Key);
        Ensure(kept.SequenceEqual(["owner", "retention"]), $"an in-place copy with the default directive must keep both annotations, listed {Py.Repr(kept)}");
        var payload = await S3Fidelity.AnnotationPayload(s3, bucket, Key, "owner");
        Ensure(payload.SequenceEqual("finance team"u8.ToArray()), $"the kept annotation's payload became {Py.Repr(payload)}");

        // The same in-place copy, now excluding annotations.
        await s3.CopyObjectAsync(InPlace(bucket, "3", "EXCLUDE"));
        head = await s3.GetObjectMetadataAsync(bucket, Key);
        Ensure(Py.Equal(Metadata(head), new Dictionary<string, string> { ["revision"] = "3" }), $"the EXCLUDE in-place copy did not replace the metadata: {Py.Repr(Metadata(head))}");
        var left = await S3Fidelity.AllAnnotationNames(s3, bucket, Key);
        Ensure(left.Count == 0, $"an in-place copy with EXCLUDE must leave no annotations, listed {Py.Repr(left)}");
        var got = await S3Fidelity.ErrorPair(() => S3Fidelity.GetAnnotation(s3, bucket, Key, "retention"), "expected the call to be refused, but it returned");
        Ensure(got == ("NoSuchAnnotation", "The specified annotation does not exist."), $"reading an excluded annotation answered {S3Fidelity.Repr(got)}");
        var body = await S3Fidelity.GetBytes(s3, bucket, Key);
        Ensure(body.SequenceEqual(Body), $"the in-place copy changed the object's bytes to {Py.Repr(body)}");
    }

    private static CopyObjectRequest InPlace(string bucket, string revision, string? annotationDirective)
    {
        var request = new CopyObjectRequest
        {
            SourceBucket = bucket,
            SourceKey = Key,
            DestinationBucket = bucket,
            DestinationKey = Key,
            MetadataDirective = S3MetadataDirective.REPLACE,
        };
        request.Metadata["revision"] = revision;
        if (annotationDirective is not null)
        {
            request.AnnotationDirective = new AnnotationDirective(annotationDirective);
        }

        return request;
    }

    /// <summary><c>head["Metadata"]</c>.</summary>
    private static Dictionary<string, string> Metadata(GetObjectMetadataResponse head) => S3Fidelity.UserMetadata(head.Metadata);
}
