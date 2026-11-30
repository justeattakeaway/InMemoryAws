// Translated from behavioral/s3/check_directory_bucket_get_versioning_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-get-versioning-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketGetVersioningRejected
{
    /// <summary>Zone IDs that host S3 Express One Zone, per the documented Region table.</summary>
    private static readonly Dictionary<string, string> DocumentedExpressZones = new(StringComparer.Ordinal)
    {
        ["us-east-1"] = "use1-az4 use1-az5 use1-az6",
        ["us-east-2"] = "use2-az1 use2-az2",
        ["us-west-1"] = "usw1-az1",
        ["us-west-2"] = "usw2-az1 usw2-az3 usw2-az4",
        ["eu-west-1"] = "euw1-az1 euw1-az3",
        ["eu-central-1"] = "euc1-az1 euc1-az2",
        ["ap-northeast-1"] = "apne1-az1 apne1-az4",
        ["ap-northeast-2"] = "apne2-az3",
        ["ap-southeast-1"] = "apse1-az1",
        ["ap-southeast-2"] = "apse2-az1",
    };

    /// <summary>
    /// GetBucketVersioning on a directory bucket is refused, since directory buckets have no
    /// versioning; a rewrite there replaces the key, and a general purpose bucket answers the read.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-get-versioning-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var bucketOps = ctx.S3Control;
        var objects = ctx.S3;

        var general = await S3Fidelity.CreateBucket(ctx, "sim2real-gpv-", objects);
        var control = await objects.GetBucketVersioningAsync(general);
        Ensure(
            control.VersioningConfig?.Status is null || control.VersioningConfig.Status == VersionStatus.Off,
            $"a general purpose bucket that never had versioning reported Status {Py.Repr(control.VersioningConfig?.Status?.Value)}");

        var zones = DocumentedExpressZones.GetValueOrDefault(ctx.Region, string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Ensure(zones.Length > 0, $"no documented S3 Express One Zone zone ID for region {Py.Repr(ctx.Region)}");
        var (directory, _) = await S3Fidelity.CreateDirectoryBucket(ctx, bucketOps, FidelityContext.UniqueName("sim2real-dbv-"), zones);
        var got = await S3Fidelity.ClientError(() => bucketOps.GetBucketVersioningAsync(directory), "the call was expected to be refused but returned a success");
        var (code, message) = got;
        Ensure(code == "MethodNotAllowed", $"GetBucketVersioning on a directory bucket answered {S3Fidelity.Repr(got)}");
        Ensure(message == "The specified method is not allowed against this resource.", $"GetBucketVersioning on a directory bucket answered {S3Fidelity.Repr(got)}");

        await objects.PutObjectAsync(new PutObjectRequest { BucketName = directory, Key = "doc.txt", ContentBody = "first" });
        await objects.PutObjectAsync(new PutObjectRequest { BucketName = directory, Key = "doc.txt", ContentBody = "second-body" });
        var body = await S3Fidelity.GetBytes(objects, directory, "doc.txt");
        Ensure(body.SequenceEqual("second-body"u8.ToArray()), $"the rewritten key in the directory bucket read {Py.Repr(body)}");
        var listed = ((await objects.ListObjectsV2Async(new ListObjectsV2Request { BucketName = directory })).S3Objects ?? [])
            .Select(o => (o.Key, o.Size))
            .ToList();
        Ensure(
            listed.SequenceEqual([("doc.txt", (long?)"second-body".Length)]),
            $"a rewrite in an unversioned directory bucket must leave one object; listed [{string.Join(", ", listed.Select(o => $"({Py.Repr(o.Key)}, {o.Size})"))}]");
    }
}
