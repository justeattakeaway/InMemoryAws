// Translated from behavioral/s3/check_upload_part_copy_of_an_annotated_object_completes_without_its_annotations.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.upload-part-copy-of-an-annotated-object-completes-without-its-annotations</summary>
[Category("AwsEvaluationSuite")]
public sealed class UploadPartCopyOfAnAnnotatedObjectCompletesWithoutItsAnnotations
{
    private const string Check = "upload-part-copy-of-an-annotated-object-completes-without-its-annotations";

    /// <summary>
    /// A multipart copy built with UploadPartCopy reproduces the source bytes but none of its
    /// annotations, while a CopyObject of the same source carries them.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_CopyObject.html
    /// </summary>
    [Test]
    [DisplayName("s3.upload-part-copy-of-an-annotated-object-completes-without-its-annotations")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-behav-upcann-");

        const string source = "frames/source.bin";
        var body = Enumerable.Repeat(Enumerable.Range(0, 256).Select(i => (byte)i), 64).SelectMany(b => b).ToArray();
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = source, InputStream = new MemoryStream(body) });
        await S3Fidelity.PutAnnotation(s3, bucket, source, "camera", "north gate"u8.ToArray());

        // Positive control: a single-request copy carries the annotation.
        const string whole = "frames/copied.bin";
        await s3.CopyObjectAsync(new CopyObjectRequest { SourceBucket = bucket, SourceKey = source, DestinationBucket = bucket, DestinationKey = whole });
        var names = await S3Fidelity.SortedAnnotationNames(s3, bucket, whole);
        Ensure(names is ["camera"], $"CopyObject carried annotations {Py.Repr(names)}");

        const string assembled = "frames/assembled.bin";
        var upload = (await s3.InitiateMultipartUploadAsync(bucket, assembled)).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortQuietly(s3, bucket, assembled, upload));
        var part = await S3Fidelity.CopyPart(s3, bucket, assembled, upload, 1, source);
        await s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest { BucketName = bucket, Key = assembled, UploadId = upload, PartETags = [S3Fidelity.Part(1, part.ETag)] });

        using (var read = await s3.GetObjectAsync(bucket, assembled))
        {
            var got = await S3Fidelity.ReadBody(read);
            Ensure(got.AsSpan().SequenceEqual(body), $"the assembled object holds {got.Length} bytes, not the {body.Length}-byte source");
        }

        names = await S3Fidelity.SortedAnnotationNames(s3, bucket, assembled);
        Ensure(names.Count == 0, $"the assembled object lists annotations {Py.Repr(names)}");
        var missing = await S3Fidelity.ErrorPair(
            () => S3Fidelity.AnnotationPayload(s3, bucket, assembled, "camera"),
            "S3 answered a request it should refuse");
        Ensure(
            missing == ("NoSuchAnnotation", "The specified annotation does not exist."),
            $"reading the source's annotation on the assembled object answered {Py.Repr(missing)}");
        names = await S3Fidelity.SortedAnnotationNames(s3, bucket, source);
        Ensure(names is ["camera"], $"the source annotations changed to {Py.Repr(names)}");
    }
}
