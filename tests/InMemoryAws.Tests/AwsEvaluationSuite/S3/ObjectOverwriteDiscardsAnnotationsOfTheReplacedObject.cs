// Translated from behavioral/s3/check_object_overwrite_discards_annotations_of_the_replaced_object.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.object-overwrite-discards-annotations-of-the-replaced-object</summary>
[Category("AwsEvaluationSuite")]
public sealed class ObjectOverwriteDiscardsAnnotationsOfTheReplacedObject
{
    private const string Check = "object-overwrite-discards-annotations-of-the-replaced-object";
    private static readonly (string? Code, string? Message) MissingNote = ("NoSuchAnnotation", "The specified annotation does not exist.");

    /// <summary>
    /// In an unversioned bucket, PutObject over an annotated key replaces the object together with
    /// its annotations: the new object starts with none, while another key's annotations are untouched.
    /// </summary>
    [Test]
    [DisplayName("s3.object-overwrite-discards-annotations-of-the-replaced-object")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-annover-", tags: [new Tag { Key = "sim2real", Value = Check }]);

        const string target = "reports/weekly.pdf";
        const string bystander = "reports/monthly.pdf";
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = target, ContentBody = "%PDF-week-1" });
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = bystander, ContentBody = "%PDF-month-1" });
        foreach (var key in new[] { target, bystander })
        {
            await S3Fidelity.PutAnnotation(s3, bucket, key, "approved-by", "finance"u8.ToArray());
            await S3Fidelity.PutAnnotation(s3, bucket, key, "retention", "7y"u8.ToArray());
        }

        var before = await S3Fidelity.SortedAnnotationNames(s3, bucket, target);
        Ensure(before.SequenceEqual(["approved-by", "retention"]), $"annotations before the overwrite were {Py.Repr(before)}");

        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = target, ContentBody = "%PDF-week-2" });
        var body = await S3Fidelity.GetBytes(s3, bucket, target);
        Ensure(body.SequenceEqual("%PDF-week-2"u8.ToArray()), $"overwritten object reads back as {Py.Repr(body)}");

        var after = await S3Fidelity.SortedAnnotationNames(s3, bucket, target);
        Ensure(after.Count == 0, $"the replacement object inherited annotations {Py.Repr(after)}; expected none");
        var gone = await S3Fidelity.ErrorPair(
            () => S3Fidelity.GetAnnotation(s3, bucket, target, "approved-by"), "the call was expected to be refused but succeeded");
        Ensure(gone == MissingNote, $"annotation of the replaced object: expected {S3Fidelity.Repr(MissingNote)}, got {S3Fidelity.Repr(gone)}");

        var kept = await S3Fidelity.SortedAnnotationNames(s3, bucket, bystander);
        Ensure(kept.SequenceEqual(["approved-by", "retention"]), $"the other key's annotations changed to {Py.Repr(kept)}");
        var keptPayload = await S3Fidelity.AnnotationPayload(s3, bucket, bystander, "retention");
        Ensure(keptPayload.SequenceEqual("7y"u8.ToArray()), $"the other key's retention payload is now {Py.Repr(keptPayload)}");

        await S3Fidelity.PutAnnotation(s3, bucket, target, "approved-by", "legal"u8.ToArray());
        var fresh = await S3Fidelity.AnnotationPayload(s3, bucket, target, "approved-by");
        Ensure(fresh.SequenceEqual("legal"u8.ToArray()), $"annotation on the replacement object reads back as {Py.Repr(fresh)}");
        Ensure((await S3Fidelity.SortedAnnotationNames(s3, bucket, target)).SequenceEqual(["approved-by"]), "the replacement object should hold exactly one annotation");
    }
}
