// Translated from behavioral/s3/check_directory_bucket_get_object_non_null_version_id_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-get-object-non-null-version-id-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketGetObjectNonNullVersionIdRejected
{
    /// <summary>A well-formed version ID of the shape general purpose buckets mint.</summary>
    private const string OtherVersion = "3HL4kqtJlcpXroDTDmjVBH40Nrjfkd";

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
    /// A directory bucket serves GetObject for the null version ID only: any other VersionId is
    /// refused and the object stays readable, both plainly and as the null version.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-get-object-non-null-version-id-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var bucketOps = ctx.S3Control;
        var objects = ctx.S3;
        var zones = DocumentedExpressZones.GetValueOrDefault(ctx.Region, string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Ensure(zones.Length > 0, $"no documented S3 Express One Zone zone ID for region {Py.Repr(ctx.Region)}");
        var (directory, _) = await S3Fidelity.CreateDirectoryBucket(ctx, bucketOps, FidelityContext.UniqueName("sim2real-dbn-"), zones);
        var payload = "directory object body"u8.ToArray();
        await objects.PutObjectAsync(new PutObjectRequest { BucketName = directory, Key = "item.bin", InputStream = new MemoryStream(payload) });

        using (var asNull = await objects.GetObjectAsync(new GetObjectRequest { BucketName = directory, Key = "item.bin", VersionId = "null" }))
        {
            Ensure((await S3Fidelity.ReadBody(asNull)).SequenceEqual(payload), "GetObject with VersionId null did not return the body");
        }

        var got = await S3Fidelity.ClientError(
            () => objects.GetObjectAsync(new GetObjectRequest { BucketName = directory, Key = "item.bin", VersionId = OtherVersion }),
            "the call was expected to be refused but returned a success");
        Ensure(got == ("InvalidArgument", "Invalid version id specified"), $"GetObject with a non-null VersionId on a directory bucket answered {S3Fidelity.Repr(got)}");

        var plain = await S3Fidelity.GetBytes(objects, directory, "item.bin");
        Ensure(plain.SequenceEqual(payload), $"after the refused read the object reads {Py.Repr(plain)}");
    }
}
