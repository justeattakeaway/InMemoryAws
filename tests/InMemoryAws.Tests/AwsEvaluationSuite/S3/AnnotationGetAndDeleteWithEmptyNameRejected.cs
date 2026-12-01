// Translated from behavioral/s3/check_annotation_get_and_delete_with_empty_name_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.annotation-get-and-delete-with-empty-name-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class AnnotationGetAndDeleteWithEmptyNameRejected
{
    private const string Check = "annotation-get-and-delete-with-empty-name-rejected";
    private const string Key = "media/clip-0001.json";
    private static readonly (string? Code, string? Message, int Status) NameRequired =
        ("UserAnnotationNameMustBeSpecified", "You must specify a user annotation name.", 400);

    /// <summary>
    /// GetObjectAnnotation and DeleteObjectAnnotation with an empty name are refused as a missing
    /// name and leave both annotations in place; a one-character name reads and deletes normally.
    /// </summary>
    [Test]
    [DisplayName("s3.annotation-get-and-delete-with-empty-name-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-ann-noname-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, ContentBody = "{\"frames\":240}" });
        var stored = new Dictionary<string, byte[]> { ["z"] = "shortest"u8.ToArray(), ["caption"] = "a harbour at dusk"u8.ToArray() };
        foreach (var (name, payload) in stored)
        {
            await S3Fidelity.PutAnnotation(s3, bucket, Key, name, payload);
        }

        // The .NET SDK refuses an empty AnnotationName before sending: the requests boto3 sends go out raw.
        var got = Answer(await S3Fidelity.SignedRaw(ctx, "GET", bucket, Key, [("annotation", ""), ("annotationName", "")]));
        Ensure(got == NameRequired, $"GetObjectAnnotation with an empty name answered {S3Fidelity.Repr(got)}");
        got = Answer(await S3Fidelity.SignedRaw(ctx, "DELETE", bucket, Key, [("annotation", ""), ("annotationName", "")]));
        Ensure(got == NameRequired, $"DeleteObjectAnnotation with an empty name answered {S3Fidelity.Repr(got)}");

        var listed = await S3Fidelity.ListAnnotations(s3, bucket, Key);
        var names = S3Fidelity.AnnotationNames(listed).Order(StringComparer.Ordinal).ToList();
        var expected = stored.Keys.Order(StringComparer.Ordinal).ToList();
        Ensure(names.SequenceEqual(expected), $"after the refused delete the object lists {Py.Repr(names)}");
        Ensure(listed.AnnotationCount == 2, $"AnnotationCount is {Py.Repr(listed.AnnotationCount)}, expected 2");
        foreach (var (name, payload) in stored)
        {
            var read = await S3Fidelity.AnnotationPayload(s3, bucket, Key, name);
            Ensure(read.SequenceEqual(payload), $"annotation {Py.Repr(name)} reads {Py.Repr(read)}, expected {Py.Repr(payload)}");
        }

        // The shortest legal name is the empty name's neighbour on the delete surface.
        await s3.DeleteObjectAnnotationAsync(new DeleteObjectAnnotationRequest { BucketName = bucket, Key = Key, AnnotationName = "z" });
        listed = await S3Fidelity.ListAnnotations(s3, bucket, Key);
        names = S3Fidelity.AnnotationNames(listed);
        Ensure(names.SequenceEqual(["caption"]), $"deleting 'z' left the object listing {Py.Repr(names)}, expected ['caption']");
    }

    /// <summary>A raw answer as <c>_refusal</c> reports it: (code, message, HTTP status); a success fails the check.</summary>
    private static (string? Code, string? Message, int Status) Answer((int Status, string? Code, string? Message) raw) =>
        raw.Status < 300
            ? throw Fail($"the call was expected to be refused but returned HTTP {raw.Status}")
            : (raw.Code, raw.Message, raw.Status);
}
