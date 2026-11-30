// Translated from behavioral/s3/check_annotation_stale_if_match_rejected_before_the_annotation_name_is_resolved.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.annotation-stale-if-match-rejected-before-the-annotation-name-is-resolved</summary>
[Category("AwsEvaluationSuite")]
public sealed class AnnotationStaleIfMatchRejectedBeforeTheAnnotationNameIsResolved
{
    private static readonly (string? Code, string? Message) Precondition = ("PreconditionFailed", "At least one of the pre-conditions you specified did not hold");

    /// <summary>
    /// A stale ObjectIfMatch is refused whether the annotation exists or not: rewriting one keeps
    /// its payload, and deleting a name never written is refused, while the current ETag succeeds.
    /// </summary>
    [Test]
    [DisplayName("s3.annotation-stale-if-match-rejected-before-the-annotation-name-is-resolved")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-annstale-");

        const string key = "tickets/ticket-4411.json";
        var stale = (await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "{\"ticket\": 4411, \"state\": \"new\"}" })).ETag;
        var current = (await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "{\"ticket\": 4411, \"state\": \"triaged\"}" })).ETag;
        Ensure(stale != current, $"rewriting the object kept its ETag {Py.Repr(current)}");

        await S3Fidelity.PutAnnotation(s3, bucket, key, "status", "open"u8.ToArray(), objectIfMatch: current);

        var rewrite = await S3Fidelity.ErrorPair(
            () => S3Fidelity.PutAnnotation(s3, bucket, key, "status", "closed"u8.ToArray(), objectIfMatch: stale),
            "the call was expected to be refused but succeeded");
        Ensure(rewrite == Precondition, $"rewriting an existing annotation with a stale ETag gave {S3Fidelity.Repr(rewrite)}");
        var kept = await S3Fidelity.AnnotationPayload(s3, bucket, key, "status");
        Ensure(kept.SequenceEqual("open"u8.ToArray()), $"the refused rewrite changed the payload to {Py.Repr(kept)}");

        var absent = await S3Fidelity.ErrorPair(
            () => s3.DeleteObjectAnnotationAsync(new DeleteObjectAnnotationRequest { BucketName = bucket, Key = key, AnnotationName = "assignee", ObjectIfMatch = stale }),
            "the call was expected to be refused but succeeded");
        Ensure(absent == Precondition, $"deleting a never-written annotation with a stale ETag should fail its precondition, got {S3Fidelity.Repr(absent)}");

        // The legal neighbour: the same delete with the current ETag is accepted for an absent name.
        await s3.DeleteObjectAnnotationAsync(new DeleteObjectAnnotationRequest { BucketName = bucket, Key = key, AnnotationName = "assignee", ObjectIfMatch = current });
        var names = S3Fidelity.AnnotationNames(await S3Fidelity.ListAnnotations(s3, bucket, key));
        Ensure(names.SequenceEqual(["status"]), $"the object should carry only 'status', it lists {Py.Repr(names)}");

        await S3Fidelity.PutAnnotation(s3, bucket, key, "status", "closed"u8.ToArray(), objectIfMatch: current);
        var rewritten = await S3Fidelity.AnnotationPayload(s3, bucket, key, "status");
        Ensure(rewritten.SequenceEqual("closed"u8.ToArray()), $"a rewrite with the current ETag should read 'closed', got {Py.Repr(rewritten)}");
    }
}
