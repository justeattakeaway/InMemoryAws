// Translated from behavioral/s3/check_directory_bucket_base_name_hyphen_at_either_end_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-base-name-hyphen-at-either-end-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketBaseNameHyphenAtEitherEndRejected
{
    /// <summary>
    /// One Availability Zone ID per Region that serves S3 Express One Zone; zone IDs are physical,
    /// so the same ID names the same zone in every account.
    /// </summary>
    private static readonly Dictionary<string, string> ExpressZone = new(StringComparer.Ordinal)
    {
        ["us-east-1"] = "use1-az4",
        ["us-east-2"] = "use2-az1",
        ["us-west-2"] = "usw2-az1",
        ["eu-west-1"] = "euw1-az1",
        ["ap-northeast-1"] = "apne1-az1",
    };

    private const string InvalidNameMessage = "The specified bucket is not valid.";

    /// <summary>
    /// A directory bucket base name that starts or ends with a hyphen is refused InvalidBucketName,
    /// while the same letters without the hyphen create a listable, headable directory bucket.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-base-name-hyphen-at-either-end-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        Ensure(ExpressZone.TryGetValue(ctx.Region, out var zone), $"no S3 Express One Zone Availability Zone ID is known for region {Py.Repr(ctx.Region)}");
        var s3 = ctx.S3Control;
        var baseName = FidelityContext.UniqueName("sim2real-dbn");
        var suffix = $"--{zone}--x-s3";

        var good = $"{baseName}{suffix}";
        await S3Fidelity.CreateDirectoryBucketRaw(s3, good, S3Fidelity.DirectoryConfiguration(zone));
        ctx.OnCleanup(S3Fidelity.DeleteBucketTeardown(s3, good, "NoSuchBucket"));
        await s3.HeadBucketAsync(new HeadBucketRequest { BucketName = good });
        Ensure((await S3Fidelity.DirectoryBucketNames(s3)).Contains(good), "the control directory bucket is not listed");

        var leading = $"-{baseName}{suffix}";
        var trailing = $"{baseName}-{suffix}";
        foreach (var (name, where) in new[] { (leading, "a leading"), (trailing, "a trailing") })
        {
            // Registered before the create in case it is accepted; an invalid name is never a bucket.
            ctx.OnCleanup(S3Fidelity.DeleteBucketTeardown(s3, name, "NoSuchBucket", "InvalidBucketName"));
            // The .NET SDK won't send a directory bucket name that isn't a valid host name; boto3 does.
            var (status, code, message) = await S3Fidelity.CreateDirectoryBucketOnTheWire(ctx, name, zone);
            Ensure(status >= 300, "the call was expected to be refused but succeeded");
            var got = (code, message);
            Ensure(
                got == ("InvalidBucketName", InvalidNameMessage),
                $"a base name with {where} hyphen should be refused InvalidBucketName with {Py.Repr(InvalidNameMessage)}; got {S3Fidelity.Repr(got)}");
        }

        var listed = await S3Fidelity.DirectoryBucketNames(s3);
        Ensure(listed.Contains(good), "the control directory bucket disappeared from the listing");
        var stray = new[] { leading, trailing }.Where(listed.Contains).Order(StringComparer.Ordinal).ToList();
        Ensure(stray.Count == 0, $"refused names were created anyway: {stray.Count} listed");
    }
}
