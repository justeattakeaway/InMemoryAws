// Translated from behavioral/s3/check_create_bucket_directory_name_zone_unlike_its_location_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.create-bucket-directory-name-zone-unlike-its-location-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateBucketDirectoryNameZoneUnlikeItsLocationRejected
{
    /// <summary>Two Availability Zone IDs per Region that host directory buckets; the IDs are account-neutral.</summary>
    private static readonly Dictionary<string, (string Home, string Other)> ZonesByRegion = new(StringComparer.Ordinal)
    {
        ["us-west-2"] = ("usw2-az1", "usw2-az3"),
        ["us-east-1"] = ("use1-az4", "use1-az5"),
    };

    /// <summary>
    /// CreateBucket refuses a directory bucket whose name's zone ID differs from the Availability
    /// Zone it is created in, creating nothing; the same base name with the matching zone succeeds.
    /// </summary>
    [Test]
    [DisplayName("s3.create-bucket-directory-name-zone-unlike-its-location-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        Ensure(ZonesByRegion.TryGetValue(ctx.Region, out var zones), $"no directory bucket Availability Zones are known for region {Py.Repr(ctx.Region)}");
        var (home, other) = zones;
        var control = ctx.S3Control;
        var baseName = FidelityContext.UniqueName("sim2real-dirname-");
        var wrong = $"{baseName}--{other}--x-s3";
        var right = $"{baseName}--{home}--x-s3";

        // Registered first so an unexpected acceptance is still deleted.
        ctx.OnCleanup(S3Fidelity.DeleteBucketTeardown(control, wrong, "NoSuchBucket"));
        var got = await S3Fidelity.ClientError(
            () => S3Fidelity.CreateDirectoryBucketRaw(control, wrong, S3Fidelity.DirectoryConfiguration(home)),
            "the call was expected to be refused but succeeded");
        Ensure(
            got == ("InvalidRequest", "Invalid Name value for Location configuration."),
            $"a name carrying zone {Py.Repr(other)} created in zone {Py.Repr(home)} was answered {S3Fidelity.Repr(got)}");

        await S3Fidelity.CreateDirectoryBucketRaw(control, right, S3Fidelity.DirectoryConfiguration(home));
        ctx.OnCleanup(S3Fidelity.DeleteBucketTeardown(control, right, "NoSuchBucket"));

        // A listing may trail the create; poll until the created bucket is listed.
        var listed = await S3Fidelity.DirectoryBucketNamesUntil(
            control, names => names.Contains(right), Math.Max(10.0, Math.Min(60.0, ctx.TimeLeftSeconds - 30.0)));
        Ensure(listed.Contains(right), "the bucket created with its matching zone is missing from the listing");
        Ensure(!listed.Contains(wrong), "the refused directory bucket name appears in the listing");
    }
}
