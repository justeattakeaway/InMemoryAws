// Translated from behavioral/s3/check_directory_bucket_default_storage_class_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-default-storage-class-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketDefaultStorageClassRejected
{
    private const string Check = "directory-bucket-default-storage-class-rejected";
    private const string UnimplementedMessage = "The information you provided implies functionality that is not implemented.";
    private const string DisallowedMessage = "The specified method is not allowed against this resource.";

    /// <summary>
    /// A directory bucket has no default storage class: setting and reading one are refused and its
    /// objects stay EXPRESS_ONEZONE, while a general purpose bucket accepts the same setting.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-default-storage-class-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var objects = ctx.S3;
        var buckets = ctx.S3Control;

        var general = await S3Fidelity.CreateBucket(ctx, "sim2real-dscgp-", client: buckets);
        await S3Fidelity.TagBucket(buckets, general, Check);
        await S3Fidelity.SetDefaultStorageClass(buckets, general, "INTELLIGENT_TIERING");
        var read = await S3Fidelity.DefaultStorageClass(buckets, general);
        Ensure(read == "INTELLIGENT_TIERING", $"the general purpose bucket read its default back as {Py.Repr(read)}");

        Ensure(S3Fidelity.ExpressZoneIds.TryGetValue(ctx.Region, out var zoneIds), $"no One Zone zone ids are known for region {Py.Repr(ctx.Region)}");
        var baseName = FidelityContext.UniqueName("sim2real-dscdir-");
        var answers = new List<string>();
        string? directory = null;
        foreach (var zoneId in zoneIds)
        {
            var name = $"{baseName}--{zoneId}--x-s3";
            var refused = await FidelityContext.CaptureError(() => S3Fidelity.CreateDirectoryBucketRaw(
                buckets, name, S3Fidelity.DirectoryConfiguration(zoneId, tags: [new Tag { Key = "sim2real", Value = Check }])));
            if (refused is not null)
            {
                answers.Add($"{zoneId}: {refused.Code}");
                continue;
            }

            ctx.OnCleanup(() => S3Fidelity.EmptyAndDeleteDirectoryBucket(buckets, name));
            directory = name;
            break;
        }

        Ensure(directory is not null, $"every zone refused a directory bucket: {Py.Repr(answers)}");

        var (setCode, setMessage) = await S3Fidelity.ErrorPair(() => S3Fidelity.SetDefaultStorageClass(buckets, directory, "INTELLIGENT_TIERING"), "the call was accepted");
        Ensure(setCode == "NotImplemented", $"setting a directory bucket's default gave {Py.Repr(setCode)}");
        Ensure(setMessage == UnimplementedMessage, $"the set refusal said {Py.Repr(setMessage)}");
        var (readCode, readMessage) = await S3Fidelity.ErrorPair(() => S3Fidelity.DefaultStorageClass(buckets, directory), "the call was accepted");
        Ensure(readCode == "MethodNotAllowed", $"reading a directory bucket's default gave {Py.Repr(readCode)}");
        Ensure(readMessage == DisallowedMessage, $"the read refusal said {Py.Repr(readMessage)}");

        const string key = "batch/part-0001.json";
        await objects.PutObjectAsync(new PutObjectRequest { BucketName = directory, Key = key, ContentBody = "{\"batch\": 1}" });
        var stored = (await objects.GetObjectMetadataAsync(directory, key)).StorageClass?.Value;
        Ensure(stored == "EXPRESS_ONEZONE", $"an object in the directory bucket was stored as {Py.Repr(stored)} after the refused default");
        await objects.PutObjectAsync(new PutObjectRequest { BucketName = general, Key = key, ContentBody = "{\"batch\": 1}" });
        var tiered = (await objects.GetObjectMetadataAsync(general, key)).StorageClass?.Value;
        Ensure(tiered == "INTELLIGENT_TIERING", $"the same object in the general purpose bucket was stored as {Py.Repr(tiered)}");
    }
}
