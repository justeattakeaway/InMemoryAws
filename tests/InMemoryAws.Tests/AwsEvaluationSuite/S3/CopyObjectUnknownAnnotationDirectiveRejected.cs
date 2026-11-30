// Translated from behavioral/s3/check_copy_object_unknown_annotation_directive_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.copy-object-unknown-annotation-directive-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CopyObjectUnknownAnnotationDirectiveRejected
{
    private const string Check = "copy-object-unknown-annotation-directive-rejected";
    private const string RefusedMessage = "The annotation directive is not valid. Valid values are COPY and EXCLUDE.";
    private static readonly byte[] Note = "{\"reviewer\": \"Jane Doe\", \"status\": \"approved\"}"u8.ToArray();

    /// <summary>
    /// CopyObject accepts only COPY or EXCLUDE as the annotation directive: COPY carries the
    /// annotation to the copy, a lowercase spelling is refused with InvalidArgument and writes no object.
    /// </summary>
    [Test]
    [DisplayName("s3.copy-object-unknown-annotation-directive-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-ann-dir-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        const string source = "drafts/report.txt";
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = source, ContentBody = "quarterly report draft" });
        await S3Fidelity.PutAnnotation(s3, bucket, source, "review", Note);

        const string copied = "final/report.txt";
        await s3.CopyObjectAsync(new CopyObjectRequest
        {
            SourceBucket = bucket, SourceKey = source, DestinationBucket = bucket, DestinationKey = copied,
            AnnotationDirective = AnnotationDirective.COPY,
        });
        var carried = await S3Fidelity.AnnotationPayload(s3, bucket, copied, "review");
        Ensure(carried.SequenceEqual(Note), $"COPY gave the copy annotation payload {Py.Repr(carried)}, expected {Py.Repr(Note)}");

        const string refused = "archive/report.txt";
        // The .NET SDK sends its own spelling of a known directive: the copy boto3 sends goes out raw.
        var (status, code, message) = await S3Fidelity.SignedRaw(
            ctx, "PUT", bucket, refused, [],
            new Dictionary<string, string>
            {
                ["x-amz-copy-source"] = $"/{bucket}/{source}",
                ["x-amz-object-annotation-directive"] = "copy",
            });
        Ensure(status >= 300, $"the call was expected to be refused but succeeded with HTTP {status}");
        Ensure(code == "InvalidArgument", $"a lowercase annotation directive answered {Py.Repr(code)}: {Py.Repr(message)}");
        Ensure(message == RefusedMessage, $"InvalidArgument carried message {Py.Repr(message)}");

        var (headCode, _) = await S3Fidelity.HeadErrorPair(() => s3.GetObjectMetadataAsync(bucket, refused));
        Ensure(headCode == "404", $"the refused copy's key answered HeadObject with {Py.Repr(headCode)}, expected 404");

        var present = await S3CoreFidelity.ListAllKeys(s3, bucket);
        present.Sort(StringComparer.Ordinal);
        Ensure(present.SequenceEqual([source, copied]), $"after the refused copy the bucket holds {Py.Repr(present)}");

        var names = await S3Fidelity.SortedAnnotationNames(s3, bucket, source);
        Ensure(names.SequenceEqual(["review"]), $"the source's annotations became {Py.Repr(names)} after the copies");
    }
}
