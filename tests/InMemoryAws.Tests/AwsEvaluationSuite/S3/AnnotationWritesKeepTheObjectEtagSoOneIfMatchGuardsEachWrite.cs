// Translated from behavioral/s3/check_annotation_writes_keep_the_object_etag_so_one_if_match_guards_each_write.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.annotation-writes-keep-the-object-etag-so-one-if-match-guards-each-write</summary>
[Category("AwsEvaluationSuite")]
public sealed class AnnotationWritesKeepTheObjectEtagSoOneIfMatchGuardsEachWrite
{
    private static readonly byte[] Body = "invoice 2207: 3 items, total 41.90"u8.ToArray();

    /// <summary>
    /// Writing, rewriting and deleting annotations leaves the object's ETag, size and bytes as
    /// they were, so the ETag read once still satisfies ObjectIfMatch on every write.
    /// </summary>
    [Test]
    [DisplayName("s3.annotation-writes-keep-the-object-etag-so-one-if-match-guards-each-write")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-annetag-");

        const string key = "billing/invoice-2207.txt";
        var etag = (await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(Body) })).ETag;
        var before = await s3.GetObjectMetadataAsync(bucket, key);
        Ensure(before.ETag == etag, $"HeadObject reports {Py.Repr(before.ETag)}, PutObject returned {Py.Repr(etag)}");

        await S3Fidelity.PutAnnotation(s3, bucket, key, "approver", "finance-desk"u8.ToArray(), objectIfMatch: etag);
        await S3Fidelity.PutAnnotation(s3, bucket, key, "cost-center", "cc-118"u8.ToArray(), objectIfMatch: etag);
        await S3Fidelity.PutAnnotation(s3, bucket, key, "approver", "finance-desk, countersigned"u8.ToArray(), objectIfMatch: etag);
        await s3.DeleteObjectAnnotationAsync(new DeleteObjectAnnotationRequest { BucketName = bucket, Key = key, AnnotationName = "cost-center", ObjectIfMatch = etag });

        var after = await s3.GetObjectMetadataAsync(bucket, key);
        Ensure(after.ETag == etag, $"annotation writes moved the object ETag from {Py.Repr(etag)} to {Py.Repr(after.ETag)}");
        Ensure(after.ContentLength == Body.Length, $"the object should stay {Body.Length} bytes, HeadObject reports {Py.Repr(after.ContentLength)}");
        var data = await S3Fidelity.GetBytes(s3, bucket, key);
        Ensure(data.SequenceEqual(Body), $"annotation writes changed the object bytes to {Py.Repr(data)}");

        var names = await S3Fidelity.SortedAnnotationNames(s3, bucket, key);
        Ensure(names.SequenceEqual(["approver"]), $"after deleting 'cost-center' the object lists {Py.Repr(names)}");
        var final = await S3Fidelity.AnnotationPayload(s3, bucket, key, "approver");
        Ensure(final.SequenceEqual("finance-desk, countersigned"u8.ToArray()), $"the rewritten annotation reads back as {Py.Repr(final)}");
    }
}
