// Translated from behavioral/s3/check_annotation_delete_by_invalid_character_name_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.annotation-delete-by-invalid-character-name-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class AnnotationDeleteByInvalidCharacterNameRejected
{
    private const string Check = "annotation-delete-by-invalid-character-name-rejected";
    private const string Key = "ledger/2025/entries.csv";
    private const string Stored = "draft-notes";
    private static readonly (string? Code, string? Message, int Status) BadChars = ("InvalidAnnotation", "Your annotation name contains invalid characters.", 400);
    private static readonly (string? Code, string? Message, int Status) Absent = ("NoSuchAnnotation", "The specified annotation does not exist.", 404);

    /// <summary>
    /// Deleting or reading an annotation by a name with a space, slash or '!' is refused as an
    /// invalid name and removes nothing, while the stored name's own delete succeeds.
    /// </summary>
    [Test]
    [DisplayName("s3.annotation-delete-by-invalid-character-name-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-ann-delchars-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, ContentBody = "id,amount\n1,10\n" });
        await S3Fidelity.PutAnnotation(s3, bucket, Key, Stored, "{\"state\":\"draft\"}"u8.ToArray());
        var names = await S3Fidelity.SortedAnnotationNames(s3, bucket, Key);
        Ensure(names.SequenceEqual([Stored]), $"after one put the object lists {Py.Repr(names)}");

        // Each spelling differs from the stored name only by one character outside the allowed set.
        foreach (var bad in new[] { "draft notes", "draft/notes", "draft!notes" })
        {
            var got = await S3Fidelity.RefusalWithStatus(() => s3.DeleteObjectAnnotationAsync(new DeleteObjectAnnotationRequest { BucketName = bucket, Key = Key, AnnotationName = bad }));
            Ensure(got == BadChars, $"DeleteObjectAnnotation of {Py.Repr(bad)} answered {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(BadChars)}");
            got = await S3Fidelity.RefusalWithStatus(() => s3.GetObjectAnnotationAsync(new GetObjectAnnotationRequest { BucketName = bucket, Key = Key, AnnotationName = bad }));
            Ensure(got == BadChars, $"GetObjectAnnotation of {Py.Repr(bad)} answered {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(BadChars)}");
        }

        names = await S3Fidelity.SortedAnnotationNames(s3, bucket, Key);
        Ensure(names.SequenceEqual([Stored]), $"refused deletes changed the object's annotations to {Py.Repr(names)}");
        var payload = await S3Fidelity.AnnotationPayload(s3, bucket, Key, Stored);
        Ensure(payload.SequenceEqual("{\"state\":\"draft\"}"u8.ToArray()), $"the stored annotation now reads {Py.Repr(payload)}");

        await s3.DeleteObjectAnnotationAsync(new DeleteObjectAnnotationRequest { BucketName = bucket, Key = Key, AnnotationName = Stored });
        var absent = await S3Fidelity.RefusalWithStatus(() => s3.GetObjectAnnotationAsync(new GetObjectAnnotationRequest { BucketName = bucket, Key = Key, AnnotationName = Stored }));
        Ensure(absent == Absent, $"reading the deleted annotation answered {S3Fidelity.Repr(absent)}, expected {S3Fidelity.Repr(Absent)}");
        names = await S3Fidelity.SortedAnnotationNames(s3, bucket, Key);
        Ensure(names.Count == 0, $"after its delete the object still lists {Py.Repr(names)}");
    }
}
