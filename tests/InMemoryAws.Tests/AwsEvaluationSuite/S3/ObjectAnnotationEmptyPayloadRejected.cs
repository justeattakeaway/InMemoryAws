// Translated from behavioral/s3/check_object_annotation_empty_payload_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.object-annotation-empty-payload-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ObjectAnnotationEmptyPayloadRejected
{
    private const string Check = "object-annotation-empty-payload-rejected";
    private static readonly (string? Code, string? Message) EmptyRefused = ("EntityTooSmall", "Your proposed upload is smaller than the minimum allowed size");
    private static readonly (string? Code, string? Message) MissingNote = ("NoSuchAnnotation", "The specified annotation does not exist.");

    /// <summary>
    /// A zero-byte annotation payload is refused with EntityTooSmall while a one-byte one is stored,
    /// and the refusal neither creates the annotation nor clears an existing one of that name.
    /// </summary>
    [Test]
    [DisplayName("s3.object-annotation-empty-payload-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-annempty-", tags: [new Tag { Key = "sim2real", Value = Check }]);

        const string key = "ledger/2026-q1.csv";
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "id,amount\n1,40\n" });

        // The legal neighbour: the documented minimum of one byte is accepted and reads back.
        await S3Fidelity.PutAnnotation(s3, bucket, key, "reviewer", "y"u8.ToArray());
        var keptBytes = await S3Fidelity.AnnotationPayload(s3, bucket, key, "reviewer");
        Ensure(keptBytes.SequenceEqual("y"u8.ToArray()), $"one-byte payload read back as {Py.Repr(keptBytes)}, expected b'y'");

        var fresh = await S3Fidelity.ErrorPair(() => S3Fidelity.PutAnnotation(s3, bucket, key, "summary", []), "the call was expected to be refused but succeeded");
        Ensure(fresh == EmptyRefused, $"empty payload on a new name: expected {S3Fidelity.Repr(EmptyRefused)}, got {S3Fidelity.Repr(fresh)}");

        var missing = await S3Fidelity.ErrorPair(() => S3Fidelity.GetAnnotation(s3, bucket, key, "summary"), "the call was expected to be refused but succeeded");
        Ensure(missing == MissingNote, $"refused annotation must not exist: expected {S3Fidelity.Repr(MissingNote)}, got {S3Fidelity.Repr(missing)}");

        var overwrite = await S3Fidelity.ErrorPair(() => S3Fidelity.PutAnnotation(s3, bucket, key, "reviewer", []), "the call was expected to be refused but succeeded");
        Ensure(overwrite == EmptyRefused, $"empty payload over an existing name: expected {S3Fidelity.Repr(EmptyRefused)}, got {S3Fidelity.Repr(overwrite)}");

        var afterBytes = await S3Fidelity.AnnotationPayload(s3, bucket, key, "reviewer");
        Ensure(afterBytes.SequenceEqual("y"u8.ToArray()), $"refused overwrite changed the stored payload to {Py.Repr(afterBytes)}");

        var names = await S3Fidelity.SortedAnnotationNames(s3, bucket, key);
        Ensure(names.SequenceEqual(["reviewer"]), $"object annotations after the refusals were {Py.Repr(names)}, expected ['reviewer']");
    }
}
