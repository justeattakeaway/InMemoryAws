// Translated from behavioral/s3/check_copy_object_into_a_directory_bucket_with_the_copy_annotation_directive_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.copy-object-into-a-directory-bucket-with-the-copy-annotation-directive-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CopyObjectIntoADirectoryBucketWithTheCopyAnnotationDirectiveRejected
{
    private const string Check = "copy-object-into-a-directory-bucket-with-the-copy-annotation-directive-rejected";

    /// <summary>Directory buckets live in one Availability Zone, named by its account-independent AZ ID.</summary>
    private static readonly Dictionary<string, string[]> ZoneIds = new(StringComparer.Ordinal)
    {
        ["us-east-1"] = ["use1-az4", "use1-az5", "use1-az6"],
        ["us-east-2"] = ["use2-az1", "use2-az2"],
        ["us-west-2"] = ["usw2-az1", "usw2-az3", "usw2-az4"],
    };

    /// <summary>
    /// CopyObject into a directory bucket with AnnotationDirective COPY is refused as not implemented
    /// and writes nothing, while the same copy with EXCLUDE lands the source bytes.
    /// </summary>
    [Test]
    [DisplayName("s3.copy-object-into-a-directory-bucket-with-the-copy-annotation-directive-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var control = ctx.S3Control;

        var sourceBucket = await S3Fidelity.GeneralPurposeBucket(ctx, s3, "sim2real-behav-dirsrc-", Check);
        const string source = "batches/input.csv";
        var body = "id,qty\n1,4\n2,9\n"u8.ToArray();
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = sourceBucket, Key = source, InputStream = new MemoryStream(body) });
        await S3Fidelity.PutAnnotation(s3, sourceBucket, source, "origin", "nightly export"u8.ToArray());

        Ensure(ZoneIds.TryGetValue(ctx.Region, out var zones), $"no directory bucket Availability Zone IDs are listed for {Py.Repr(ctx.Region)}");
        var (target, _) = await S3Fidelity.CreateDirectoryBucket(ctx, control, FidelityContext.UniqueName("sim2real-behav-dirann-"), zones);

        // Legal neighbour: excluding annotations makes the copy into the directory bucket succeed.
        const string excluded = "batches/excluded.csv";
        await s3.CopyObjectAsync(new CopyObjectRequest
        {
            SourceBucket = sourceBucket,
            SourceKey = source,
            DestinationBucket = target,
            DestinationKey = excluded,
            AnnotationDirective = AnnotationDirective.EXCLUDE,
        });
        var landed = await S3Fidelity.GetBytes(s3, target, excluded);
        Ensure(landed.SequenceEqual(body), $"the EXCLUDE copy in the directory bucket holds {Py.Repr(landed)}");

        const string refusedKey = "batches/with-annotations.csv";
        var got = await S3Fidelity.ErrorWithStatus(
            () => s3.CopyObjectAsync(new CopyObjectRequest
            {
                SourceBucket = sourceBucket,
                SourceKey = source,
                DestinationBucket = target,
                DestinationKey = refusedKey,
                AnnotationDirective = AnnotationDirective.COPY,
            }),
            "S3 accepted a request it should refuse");
        Ensure(
            (got.Status, got.Code, got.Message) == (501, "NotImplemented", "Annotations are not supported for S3 directory buckets."),
            $"copying annotations into a directory bucket answered ({got.Status}, {Py.Repr(got.Code)}, {Py.Repr(got.Message)})");
        var absent = await S3Fidelity.ErrorWithStatus(() => s3.GetObjectAsync(target, refusedKey), "S3 accepted a request it should refuse");
        Ensure(
            (absent.Status, absent.Code, absent.Message) == (404, "NoSuchKey", "The specified key does not exist."),
            $"reading the refused copy answered ({absent.Status}, {Py.Repr(absent.Code)}, {Py.Repr(absent.Message)})");

        var kept = S3Fidelity.AnnotationNames(await S3Fidelity.ListAnnotations(s3, sourceBucket, source));
        Ensure(kept.SequenceEqual(["origin"]), $"the source annotations became {Py.Repr(kept)}");
    }
}
