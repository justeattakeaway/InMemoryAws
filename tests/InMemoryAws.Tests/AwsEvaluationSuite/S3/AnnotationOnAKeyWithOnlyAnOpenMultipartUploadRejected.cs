// Translated from behavioral/s3/check_annotation_on_a_key_with_only_an_open_multipart_upload_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.annotation-on-a-key-with-only-an-open-multipart-upload-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class AnnotationOnAKeyWithOnlyAnOpenMultipartUploadRejected
{
    private const string Check = "annotation-on-a-key-with-only-an-open-multipart-upload-rejected";
    private static readonly (string?, string?) KeyMissing = ("NoSuchKey", "The specified key does not exist.");
    private static readonly (string?, string?) AnnotationMissing = ("NoSuchAnnotation", "The specified annotation does not exist.");

    /// <summary>
    /// An open multipart upload is not an object: annotating its key is refused NoSuchKey and
    /// writes nothing, and once the upload completes the same annotation attaches to the new object.
    /// </summary>
    [Test]
    [DisplayName("s3.annotation-on-a-key-with-only-an-open-multipart-upload-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-annmpu-");

        const string key = "uploads/scan-0042.tiff";
        var uploadId = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = key })).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortUnlessGone(s3, bucket, key, uploadId));
        byte[] body = [.. "II*\0"u8, .. S3Fidelity.Repeat('\x5a', 2048)];
        var etag = await S3Fidelity.UploadPartETag(s3, bucket, key, uploadId, 1, body);

        var got = await S3Fidelity.Refusal(() => S3Fidelity.PutAnnotation(s3, bucket, key, "scanner", "bay-3"u8.ToArray()));
        Ensure(got == KeyMissing, $"annotating a key with only an open upload gave {S3Fidelity.Repr(got)}");
        got = await S3Fidelity.Refusal(() => S3Fidelity.ListAnnotations(s3, bucket, key));
        Ensure(got == KeyMissing, $"listing annotations of a key with only an open upload gave {S3Fidelity.Repr(got)}");
        var parts = (await s3.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = key, UploadId = uploadId })).Parts ?? [];
        Ensure(
            parts.Select(p => (p.PartNumber, p.ETag)).SequenceEqual([((int?)1, etag)]),
            $"the open upload's parts changed after the refused annotation: {Py.Repr(parts.Select(p => (p.PartNumber, p.ETag)).ToList())}");

        // Positive control: the completed object takes the identical annotation.
        await S3Fidelity.Complete(s3, bucket, key, uploadId, S3Fidelity.Part(1, etag));
        var names = S3Fidelity.AnnotationNames(await S3Fidelity.ListAnnotations(s3, bucket, key));
        Ensure(names.Count == 0, $"the completed object starts with annotations {Py.Repr(names)}");
        got = await S3Fidelity.Refusal(() => S3Fidelity.GetAnnotation(s3, bucket, key, "scanner"));
        Ensure(got == AnnotationMissing, $"the refused annotation reads back on completion as {S3Fidelity.Repr(got)}");
        await S3Fidelity.PutAnnotation(s3, bucket, key, "scanner", "bay-3"u8.ToArray());
        var read = await S3Fidelity.AnnotationPayload(s3, bucket, key, "scanner");
        Ensure(read.AsSpan().SequenceEqual("bay-3"u8), "the annotation on the completed object did not read back as 'bay-3'");
        var obj = await S3Fidelity.GetBytes(s3, bucket, key);
        Ensure(obj.AsSpan().SequenceEqual(body), $"the completed object holds {obj.Length} bytes, expected {body.Length}");
    }
}
