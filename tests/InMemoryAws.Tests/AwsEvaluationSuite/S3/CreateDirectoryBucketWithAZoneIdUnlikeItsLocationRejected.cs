// Translated from behavioral/s3/check_create_directory_bucket_with_a_zone_id_unlike_its_location_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.create-directory-bucket-with-a-zone-id-unlike-its-location-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateDirectoryBucketWithAZoneIdUnlikeItsLocationRejected
{
    /// <summary>
    /// Availability Zone IDs that serve S3 Express One Zone, from the S3 User Guide's endpoint table.
    /// AZ IDs name the same physical zone in every account.
    /// </summary>
    private static readonly Dictionary<string, string[]> ExpressZones = new(StringComparer.Ordinal)
    {
        ["us-east-1"] = ["use1-az4", "use1-az5", "use1-az6"],
        ["us-east-2"] = ["use2-az1", "use2-az2"],
        ["us-west-2"] = ["usw2-az1", "usw2-az3", "usw2-az4"],
        ["eu-north-1"] = ["eun1-az1", "eun1-az2", "eun1-az3"],
    };

    /// <summary>
    /// A directory bucket's name must carry the zone ID of the Location it is created in: the same
    /// base name ending in another zone's ID is refused and never listed, while the matching one is.
    /// </summary>
    [Test]
    [DisplayName("s3.create-directory-bucket-with-a-zone-id-unlike-its-location-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        Ensure(ExpressZones.TryGetValue(ctx.Region, out var zones) && zones.Length > 0, $"no S3 Express One Zone Availability Zone IDs are listed for {Py.Repr(ctx.Region)}");
        var s3 = ctx.S3Control;
        var baseName = FidelityContext.UniqueName("sim2real-dirzone-");

        string? home = null;
        var refusals = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var zone in zones)
        {
            var name = $"{baseName}--{zone}--x-s3";
            var error = await FidelityContext.CaptureError(() => S3Fidelity.CreateDirectoryBucketRaw(s3, name, S3Fidelity.DirectoryConfiguration(zone)));
            if (error is not null)
            {
                refusals[zone] = error.Code;
                continue;
            }

            ctx.OnCleanup(S3Fidelity.DeleteBucketTeardown(s3, name));
            home = zone;
            break;
        }

        Ensure(home is not null, $"no listed zone accepted a directory bucket named for itself: {Py.Repr(refusals)}");
        var good = $"{baseName}--{home}--x-s3";
        Ensure((await S3Fidelity.DirectoryBucketNames(s3)).Contains(good), "the bucket named for its own zone is not listed");

        var other = zones.First(z => z != home);
        var wrong = $"{baseName}--{other}--x-s3";
        var expected = ("InvalidRequest", "Invalid Name value for Location configuration.");
        // registered first: a target that wrongly creates the bucket must still have it deleted
        ctx.OnCleanup(S3Fidelity.DeleteBucketTeardown(s3, wrong));
        var got = await S3Fidelity.ClientError(
            () => S3Fidelity.CreateDirectoryBucketRaw(s3, wrong, S3Fidelity.DirectoryConfiguration(home)),
            "S3 created a bucket it should refuse");
        Ensure(
            got == expected,
            $"a name ending in another zone's ID with Location {Py.Repr(home)} gave {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(expected)}");
        Ensure(!(await S3Fidelity.DirectoryBucketNames(s3)).Contains(wrong), "the refused directory bucket is listed anyway");
    }
}
