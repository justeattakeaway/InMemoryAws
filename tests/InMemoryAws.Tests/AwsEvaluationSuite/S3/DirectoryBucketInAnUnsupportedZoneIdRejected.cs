// Translated from behavioral/s3/check_directory_bucket_in_an_unsupported_zone_id_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-in-an-unsupported-zone-id-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketInAnUnsupportedZoneIdRejected
{
    /// <summary>
    /// Per Region: (an AZ id S3 Express One Zone supports, an AZ id of the Region it does not). Each
    /// pair follows that Region's row of the "S3 Express One Zone Availability Zones and Regions" table
    /// (s3-express-Endpoints.html): the first id is listed there, the second is not.
    /// </summary>
    private static readonly Dictionary<string, (string Supported, string Unsupported)> Zones = new(StringComparer.Ordinal)
    {
        ["us-east-1"] = ("use1-az4", "use1-az1"),
        ["us-east-2"] = ("use2-az1", "use2-az3"),
        ["us-west-1"] = ("usw1-az1", "usw1-az3"),
        ["us-west-2"] = ("usw2-az1", "usw2-az2"),
        ["eu-west-1"] = ("euw1-az1", "euw1-az2"),
        ["eu-central-1"] = ("euc1-az1", "euc1-az3"),
        ["ap-northeast-1"] = ("apne1-az1", "apne1-az2"),
        ["ap-southeast-1"] = ("apse1-az1", "apse1-az2"),
        ["ap-southeast-2"] = ("apse2-az1", "apse2-az2"),
    };

    /// <summary>
    /// CreateBucket refuses a directory bucket in an AZ id of the Region that S3 Express One Zone
    /// does not serve, and creates nothing, while a supported AZ id of the same Region succeeds.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-in-an-unsupported-zone-id-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        Ensure(Zones.TryGetValue(ctx.Region, out var pair), $"no supported and unsupported AZ id pair is listed for region {Py.Repr(ctx.Region)}");
        var (supported, unsupported) = pair;
        var ctl = ctx.S3Control;
        var baseName = FidelityContext.UniqueName("sim2real-dz");

        var good = $"{baseName}a--{supported}--x-s3";
        await S3Fidelity.CreateDirectoryBucketRaw(ctl, good, S3Fidelity.DirectoryConfiguration(supported));
        ctx.OnCleanup(S3Fidelity.DeleteBucketTeardown(ctl, good));
        await ctl.HeadBucketAsync(new HeadBucketRequest { BucketName = good });

        var bad = $"{baseName}b--{unsupported}--x-s3";
        var error = await FidelityContext.CaptureError(() => S3Fidelity.CreateDirectoryBucketRaw(ctl, bad, S3Fidelity.DirectoryConfiguration(unsupported)));
        if (error is null)
        {
            ctx.OnCleanup(S3Fidelity.DeleteBucketTeardown(ctl, bad));
            throw Fail($"a directory bucket in {Py.Repr(unsupported)} was created");
        }

        var (code, message, status) = (error.Code, error.Message, (int)error.StatusCode);
        Ensure(
            (code, message, status) == ("InvalidBucketName", "The specified bucket is not valid.", 400),
            $"a directory bucket in {Py.Repr(unsupported)} answered ({Py.Repr(code)}, {Py.Repr(message)}, {status})");

        var listed = await S3Fidelity.DirectoryBucketNamesUntil(ctl, names => names.Contains(good), Math.Max(10.0, Math.Min(60.0, ctx.TimeLeftSeconds / 4)));
        Ensure(listed.Contains(good), "the bucket in the supported AZ id is missing from ListDirectoryBuckets");
        Ensure(!listed.Contains(bad), "the refused bucket is listed by ListDirectoryBuckets");
    }
}
