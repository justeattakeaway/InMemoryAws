// Translated from behavioral/s3/check_annotations_on_an_archived_object_need_no_restore.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.annotations-on-an-archived-object-need-no-restore</summary>
[Category("AwsEvaluationSuite")]
public sealed class AnnotationsOnAnArchivedObjectNeedNoRestore
{
    private const string Check = "annotations-on-an-archived-object-need-no-restore";
    private static readonly (string?, string?) ArchivedRead = ("InvalidObjectState", "The operation is not valid for the object's storage class");
    private static readonly (string?, string?) Gone = ("NoSuchAnnotation", "The specified annotation does not exist.");

    /// <summary><c>_listed(s3, bucket, key)</c>: annotation name to Size for every annotation on the key, across all pages.</summary>
    private static async Task<Dictionary<string, long?>> Listed(IAmazonS3 s3, string bucket, string key)
    {
        var found = new Dictionary<string, long?>(StringComparer.Ordinal);
        string? token = null;
        do
        {
            var page = await s3.ListObjectAnnotationsAsync(new ListObjectAnnotationsRequest { BucketName = bucket, Key = key, ContinuationToken = token });
            foreach (var entry in page.Annotations ?? [])
            {
                found[entry.AnnotationName] = entry.Size;
            }

            token = page.NextContinuationToken;
        }
        while (!string.IsNullOrEmpty(token));
        return found;
    }

    /// <summary>
    /// An object in the GLACIER class takes, serves, lists and drops annotations without a restore,
    /// while GetObject on it is still refused and no restore is started by the annotation calls.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/annotations-overview.html
    /// </summary>
    [Test]
    [DisplayName("s3.annotations-on-an-archived-object-need-no-restore")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-annarch-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        const string key = "vault/scan-0042.tif";
        var stored = await S3Fidelity.PutArchived(s3, bucket, key, "II*\0archived-scan"u8.ToArray());
        var etag = stored.ETag;

        var note = """{"reviewer": "records-team", "status": "cleared"}"""u8.ToArray();
        await S3Fidelity.PutAnnotation(s3, bucket, key, "review", note);
        await S3Fidelity.PutAnnotation(s3, bucket, key, "box-label", "shelf 7"u8.ToArray());

        var body = await S3Fidelity.AnnotationPayload(s3, bucket, key, "review");
        Ensure(body.AsSpan().SequenceEqual(note), $"the archived object's annotation read back {Py.Repr(body)}, not {Py.Repr(note)}");

        var names = await Listed(s3, bucket, key);
        Ensure(
            Py.Equal(names, new Dictionary<string, long?> { ["review"] = note.Length, ["box-label"] = "shelf 7".Length }),
            $"the archived object lists annotations {Py.Repr(names)}");

        var got = await S3Fidelity.ErrorPair(() => s3.GetObjectAsync(bucket, key), "the call was expected to be refused, but returned a response");
        Ensure(got == ArchivedRead, $"GetObject on the unrestored archived object answered {S3Fidelity.Repr(got)}");

        await s3.DeleteObjectAnnotationAsync(new DeleteObjectAnnotationRequest { BucketName = bucket, Key = key, AnnotationName = "box-label" });
        var gone = await S3Fidelity.ErrorPair(
            () => S3Fidelity.AnnotationPayload(s3, bucket, key, "box-label"), "the call was expected to be refused, but returned a response");
        Ensure(gone == Gone, $"the deleted annotation on the archived object read back {S3Fidelity.Repr(gone)}");
        var remaining = await Listed(s3, bucket, key);
        Ensure(Py.Equal(remaining, new Dictionary<string, long?> { ["review"] = note.Length }), $"after the delete the object lists {Py.Repr(remaining)}");

        var (head, restore) = await S3Fidelity.HeadWithRestore(s3, bucket, key);
        Ensure(head.StorageClass?.Value == "GLACIER", $"after the annotation calls the object reports StorageClass={Py.Repr(head.StorageClass?.Value)}");
        Ensure(restore is null, $"the annotation calls started a restore: {Py.Repr(restore)}");
        Ensure(head.ETag == etag, $"the annotation writes changed the ETag from {Py.Repr(etag)} to {Py.Repr(head.ETag)}");
    }
}
