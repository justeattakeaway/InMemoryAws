// Translated from behavioral/s3/check_copy_annotated_object_into_directory_bucket_rejected_unless_excluded.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.copy-annotated-object-into-directory-bucket-rejected-unless-excluded</summary>
[Category("AwsEvaluationSuite")]
public sealed class CopyAnnotatedObjectIntoDirectoryBucketRejectedUnlessExcluded
{
    private const string Check = "copy-annotated-object-into-directory-bucket-rejected-unless-excluded";

    /// <summary>Physical zone ids (identical in every account) that host S3 Express One Zone, per Region.</summary>
    private static readonly Dictionary<string, string[]> ExpressZones = new(StringComparer.Ordinal)
    {
        ["us-east-1"] = ["use1-az4", "use1-az5", "use1-az6"],
        ["us-east-2"] = ["use2-az1", "use2-az2"],
        ["us-west-2"] = ["usw2-az1", "usw2-az3", "usw2-az4"],
        ["eu-west-1"] = ["euw1-az1", "euw1-az3"],
        ["eu-central-1"] = ["euc1-az1", "euc1-az2"],
        ["ap-northeast-1"] = ["apne1-az1", "apne1-az4"],
    };

    private const string SourceKey = "intake/scan-0042.txt";

    private static readonly byte[] Body = "scanned page forty-two"u8.ToArray();

    private static readonly (string?, string?, int) Refused = ("NotImplemented", "Annotations are not supported for S3 directory buckets.", 501);

    /// <summary>
    /// Copying an annotated object into a directory bucket is refused 501 under the default and the
    /// COPY annotation directive, writing nothing, while the EXCLUDE directive copies the bytes.
    /// </summary>
    [Test]
    [DisplayName("s3.copy-annotated-object-into-directory-bucket-rejected-unless-excluded")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var controlPlane = ctx.S3Control;

        var source = await S3Fidelity.GeneralPurposeBucket(ctx, controlPlane, "sim2real-behav-cpann-src-", Check);

        Ensure(ExpressZones.TryGetValue(ctx.Region, out var zones), $"no S3 Express One Zone zone ids are listed for region {Py.Repr(ctx.Region)}");
        var stem = FidelityContext.UniqueName("sim2real-behav-cpann-dir-");
        string? target = null;
        var refused = new List<string>();
        foreach (var zone in zones)
        {
            var name = $"{stem}--{zone}--x-s3";
            var error = await FidelityContext.CaptureError(() => S3Fidelity.CreateDirectoryBucketRaw(
                controlPlane, name, S3Fidelity.DirectoryConfiguration(zone, tags: [new Tag { Key = "sim2real", Value = Check }])));
            if (error is not null)
            {
                refused.Add($"({Py.Repr(zone)}, {Py.Repr(error.Code)})");
                continue;
            }

            ctx.OnCleanup(() => S3Fidelity.EmptyAndDeleteDirectoryBucket(controlPlane, name));
            target = name;
            break;
        }

        Ensure(target is not null, $"no zone accepted a directory bucket: [{string.Join(", ", refused)}]");

        await s3.PutObjectAsync(new PutObjectRequest { BucketName = source, Key = SourceKey, InputStream = new MemoryStream(Body) });
        await S3Fidelity.PutAnnotation(s3, source, SourceKey, "ocr-confidence", "0.97"u8.ToArray());

        var implicitCopy = await Refusal(() => s3.CopyObjectAsync(new CopyObjectRequest { SourceBucket = source, SourceKey = SourceKey, DestinationBucket = target, DestinationKey = "implicit.txt" }));
        Ensure(implicitCopy == Refused, $"a copy with no annotation directive gave {Repr(implicitCopy)}");
        Ensure(await HeadStatus(s3, target, "implicit.txt") == 404, "the refused default copy left an object");

        var explicitCopy = await Refusal(() => s3.CopyObjectAsync(new CopyObjectRequest
        {
            SourceBucket = source,
            SourceKey = SourceKey,
            DestinationBucket = target,
            DestinationKey = "explicit.txt",
            AnnotationDirective = AnnotationDirective.COPY,
        }));
        Ensure(explicitCopy == Refused, $"a copy with AnnotationDirective=COPY gave {Repr(explicitCopy)}");
        Ensure(await HeadStatus(s3, target, "explicit.txt") == 404, "the refused COPY copy left an object");

        await s3.CopyObjectAsync(new CopyObjectRequest
        {
            SourceBucket = source,
            SourceKey = SourceKey,
            DestinationBucket = target,
            DestinationKey = "excluded.txt",
            AnnotationDirective = AnnotationDirective.EXCLUDE,
        });
        var copied = await S3Fidelity.GetBytes(s3, target, "excluded.txt");
        Ensure(copied.SequenceEqual(Body), $"the EXCLUDE copy holds {Py.Repr(copied)}, expected the source bytes {Py.Repr(Body)}");

        var names = S3Fidelity.AnnotationNames(await S3Fidelity.ListAnnotations(s3, source, SourceKey));
        Ensure(names.SequenceEqual(["ocr-confidence"]), $"the source object's annotations became {Py.Repr(names)}");
    }

    /// <summary>(code, message, HTTP status) of the ClientError the call raises; a success raises instead.</summary>
    private static async Task<(string?, string?, int)> Refusal(Func<Task> call)
    {
        var (code, status, message) = await S3Fidelity.ErrorWithStatus(call, "the copy was expected to be refused but returned a success");
        return (code, message, status);
    }

    private static string Repr((string? Code, string? Message, int Status) error) =>
        $"({Py.Repr(error.Code)}, {Py.Repr(error.Message)}, {error.Status})";

    /// <summary>HTTP status of HeadObject: 200 when the key exists, the error status otherwise.</summary>
    private static async Task<int> HeadStatus(Amazon.S3.IAmazonS3 s3, string bucket, string key)
    {
        var error = await FidelityContext.CaptureError(() => s3.GetObjectMetadataAsync(bucket, key));
        return error is null ? 200 : (int)error.StatusCode;
    }
}
