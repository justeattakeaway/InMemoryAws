// Translated from behavioral/s3/check_upload_part_copy_leaves_the_completed_object_without_source_annotations.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.upload-part-copy-leaves-the-completed-object-without-source-annotations</summary>
[Category("AwsEvaluationSuite")]
public sealed class UploadPartCopyLeavesTheCompletedObjectWithoutSourceAnnotations
{
    private const string Check = "upload-part-copy-leaves-the-completed-object-without-source-annotations";
    private const string Source = "inbound/scan.bin";
    private static readonly byte[] Body = S3Fidelity.RepeatText("scanned-page-", 64);

    /// <summary>
    /// An object assembled by UploadPartCopy from an annotated source carries none of its
    /// annotations, though its bytes match; a CopyObject of the same source keeps them.
    /// </summary>
    [Test]
    [DisplayName("s3.upload-part-copy-leaves-the-completed-object-without-source-annotations")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-behav-annmpc-");

        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Source, InputStream = new MemoryStream(Body) });
        await S3Fidelity.PutAnnotation(s3, bucket, Source, "classification", "internal"u8.ToArray());

        // Control: a single-request copy carries the annotation over.
        const string single = "copies/single.bin";
        await s3.CopyObjectAsync(new CopyObjectRequest { SourceBucket = bucket, SourceKey = Source, DestinationBucket = bucket, DestinationKey = single });
        var carried = await AnnotationPayloads(s3, bucket, single);
        Ensure(IsClassificationInternal(carried), $"CopyObject of the annotated source produced annotations {Py.Repr(carried)}");

        const string assembled = "copies/assembled.bin";
        var uploadId = (await s3.InitiateMultipartUploadAsync(bucket, assembled)).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortQuietly(s3, bucket, assembled, uploadId));
        var part = await S3Fidelity.CopyPart(s3, bucket, assembled, uploadId, 1, Source);
        await s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest { BucketName = bucket, Key = assembled, UploadId = uploadId, PartETags = [S3Fidelity.Part(1, part.ETag)] });

        using (var read = await s3.GetObjectAsync(bucket, assembled))
        {
            var body = await S3Fidelity.ReadBody(read);
            Ensure(body.AsSpan().SequenceEqual(Body), $"the assembled object holds {body.Length} bytes, not the source's");
        }

        var dropped = await AnnotationPayloads(s3, bucket, assembled);
        Ensure(dropped.Count == 0, $"the object assembled from a part copy carries annotations {Py.Repr(dropped)}");
        var source = await AnnotationPayloads(s3, bucket, Source);
        Ensure(IsClassificationInternal(source), $"the source's own annotations changed to {Py.Repr(source)}");
    }

    private static bool IsClassificationInternal(Dictionary<string, byte[]> found) =>
        found.Count == 1 && found.TryGetValue("classification", out var payload) && payload.AsSpan().SequenceEqual("internal"u8);

    /// <summary><c>_annotation_payloads</c>: every annotation's name and payload, every page.</summary>
    private static async Task<Dictionary<string, byte[]>> AnnotationPayloads(IAmazonS3 s3, string bucket, string key)
    {
        var found = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        string? token = null;
        while (true)
        {
            var page = await s3.ListObjectAnnotationsAsync(new ListObjectAnnotationsRequest { BucketName = bucket, Key = key, ContinuationToken = token });
            foreach (var name in S3Fidelity.AnnotationNames(page))
            {
                found[name] = await S3Fidelity.AnnotationPayload(s3, bucket, key, name);
            }

            token = page.NextContinuationToken;
            if (string.IsNullOrEmpty(token))
            {
                return found;
            }
        }
    }
}
