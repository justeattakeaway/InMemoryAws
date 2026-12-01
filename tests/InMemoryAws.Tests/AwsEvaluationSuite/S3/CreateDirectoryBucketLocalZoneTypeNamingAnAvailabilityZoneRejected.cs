// Translated from behavioral/s3/check_create_directory_bucket_local_zone_type_naming_an_availability_zone_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.create-directory-bucket-local-zone-type-naming-an-availability-zone-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateDirectoryBucketLocalZoneTypeNamingAnAvailabilityZoneRejected
{
    /// <summary>Availability Zone IDs (physical, the same in every account) that host directory buckets.</summary>
    private static readonly Dictionary<string, string[]> AzIds = new(StringComparer.Ordinal)
    {
        ["us-west-2"] = ["usw2-az1", "usw2-az3", "usw2-az4"],
        ["us-east-1"] = ["use1-az4", "use1-az5", "use1-az6"],
        ["us-east-2"] = ["use2-az1", "use2-az2"],
        ["eu-west-1"] = ["euw1-az1", "euw1-az3"],
        ["ap-northeast-1"] = ["apne1-az1", "apne1-az4"],
    };

    /// <summary>
    /// A directory bucket's Location of Type LocalZone must name a Local Zone: naming an Availability
    /// Zone ID is refused and creates nothing, while Type AvailabilityZone with that same ID succeeds.
    /// </summary>
    [Test]
    [DisplayName("s3.create-directory-bucket-local-zone-type-naming-an-availability-zone-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3Control;
        Ensure(AzIds.TryGetValue(ctx.Region, out var zones) && zones.Length > 0, $"no directory-bucket Availability Zone IDs known for {Py.Repr(ctx.Region)}");
        var zone = zones[0];
        var bucket = $"{FidelityContext.UniqueName("sim2real-lzt")}--{zone}--x-s3";
        // Registered first: a target that wrongly accepts the refused create leaves a bucket to delete.
        ctx.OnCleanup(S3Fidelity.DeleteBucketTeardown(s3, bucket));

        var got = await S3Fidelity.ClientError(
            () => S3Fidelity.CreateDirectoryBucketRaw(s3, bucket, S3Fidelity.DirectoryConfiguration(zone, "LocalZone", "SingleLocalZone")),
            "expected CreateBucket to be refused, it succeeded");
        var expected = ("InvalidRequest", "Invalid Data Redundancy value for Bucket configuration.");
        Ensure(got == expected, $"a LocalZone location naming {Py.Repr(zone)} answered {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(expected)}");
        Ensure(!(await S3Fidelity.DirectoryBucketNames(s3)).Contains(bucket), "the refused LocalZone create left a directory bucket listed");

        await S3Fidelity.CreateDirectoryBucketRaw(s3, bucket, S3Fidelity.DirectoryConfiguration(zone));
        var clock = FidelityTime.StartNew();
        var deadline = Math.Max(10.0, Math.Min(120.0, ctx.TimeLeftSeconds - 30.0));
        while (!(await S3Fidelity.DirectoryBucketNames(s3)).Contains(bucket))
        {
            Ensure(clock.Elapsed.TotalSeconds < deadline, "the AvailabilityZone create of the same name never listed");
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        var head = await ctx.S3.HeadBucketAsync(new Amazon.S3.Model.HeadBucketRequest { BucketName = bucket });
        var located = (head.BucketLocationType?.Value, head.BucketLocationName);
        Ensure(
            located == ("AvailabilityZone", zone),
            $"HeadBucket placed the bucket at ({Py.Repr(located.Item1)}, {Py.Repr(located.Item2)}), expected ('AvailabilityZone', {Py.Repr(zone)})");
    }
}
