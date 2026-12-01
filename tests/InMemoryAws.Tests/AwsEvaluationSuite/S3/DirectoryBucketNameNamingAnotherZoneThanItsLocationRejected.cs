// Translated from behavioral/s3/check_directory_bucket_name_naming_another_zone_than_its_location_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-name-naming-another-zone-than-its-location-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketNameNamingAnotherZoneThanItsLocationRejected
{
    /// <summary>Availability Zone IDs that host directory buckets (region-pinned data).</summary>
    private static readonly Dictionary<string, string[]> DirectoryZones = new(StringComparer.Ordinal)
    {
        ["us-west-2"] = ["usw2-az1", "usw2-az3", "usw2-az4"],
    };

    /// <summary>
    /// CreateBucket refuses a directory bucket whose name carries a zone ID other than the zone in
    /// its Location, creating nothing; the name carrying the Location's own zone ID is created.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-name-naming-another-zone-than-its-location-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        if (!DirectoryZones.TryGetValue(ctx.Region, out var zones))
        {
            throw Fail($"no directory-bucket Availability Zone IDs are listed for {Py.Repr(ctx.Region)}");
        }

        var (home, other) = (zones[0], zones[1]);
        var control = ctx.S3Control;
        var bse = FidelityContext.UniqueName("sim2real-dirzone-").ToLowerInvariant();

        var mismatched = $"{bse}--{other}--x-s3";
        // Registered first so a wrongly accepted create is still deleted.
        ctx.OnCleanup(S3Fidelity.DeleteBucketTeardown(control, mismatched));
        var got = await S3Fidelity.ClientError(
            () => S3Fidelity.CreateDirectoryBucketRaw(control, mismatched, home),
            "the call was expected to be refused but returned a success");
        Ensure(
            got == ("InvalidRequest", "Invalid Name value for Location configuration."),
            $"a name naming {Py.Repr(other)} with Location {Py.Repr(home)} was answered with {S3Fidelity.Repr(got)}");
        Ensure((await Listed(control, bse)).Count == 0, "the refused create left a directory bucket behind");

        // The legal neighbour: the name names the Location's own zone.
        var matched = $"{bse}--{home}--x-s3";
        await S3Fidelity.CreateDirectoryBucketRaw(control, matched, home);
        ctx.OnCleanup(S3Fidelity.DeleteBucketTeardown(control, matched));
        await control.HeadBucketAsync(new HeadBucketRequest { BucketName = matched });

        // The listing converges on the new bucket; poll it rather than read once.
        var wait = Math.Max(1.0, Math.Min(60.0, ctx.TimeLeftSeconds - 10.0));
        var clock = FidelityTime.StartNew();
        List<string> seen;
        while (true)
        {
            seen = await Listed(control, bse);
            if (seen.SequenceEqual([matched]) || clock.Elapsed.TotalSeconds > wait)
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        Ensure(seen.SequenceEqual([matched]), $"directory buckets under the base name are {Py.Repr(seen)}");
    }

    private static async Task<List<string>> Listed(IAmazonS3 s3, string prefix) =>
        [.. (await S3Fidelity.DirectoryBucketNames(s3)).Where(n => n.StartsWith(prefix, StringComparison.Ordinal)).Order(StringComparer.Ordinal)];
}
