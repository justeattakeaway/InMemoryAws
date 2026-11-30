// Translated from behavioral/s3/check_directory_bucket_name_naming_another_zone_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-name-naming-another-zone-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketNameNamingAnotherZoneRejected
{
    /// <summary>
    /// A directory bucket's name carries the zone ID it is created in: a name whose suffix names
    /// one zone, created in another, is refused and nothing is created; the matching suffix works.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-name-naming-another-zone-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var zones = S3Fidelity.ExpressZoneIds[ctx.Region];
        var bucketOps = ctx.S3Control;

        var bse = FidelityContext.UniqueName("sim2real-dbzone-");
        var (_, home) = await S3Fidelity.CreateDirectoryBucket(ctx, bucketOps, bse, zones, cleanup: false);
        ctx.OnCleanup(S3Fidelity.DeleteBucketTeardown(bucketOps, $"{bse}--{home}--x-s3"));
        var other = zones.First(z => z != home);

        // Break one thing: the name keeps the home zone's suffix but the location is another zone.
        var mismatched = $"{FidelityContext.UniqueName("sim2real-dbzone-")}--{home}--x-s3";
        ctx.OnCleanup(S3Fidelity.DeleteBucketTeardown(bucketOps, mismatched));
        var got = await S3Fidelity.ClientError(
            () => S3Fidelity.CreateDirectoryBucketRaw(bucketOps, mismatched, other),
            "the call was expected to be refused but returned a success");
        Ensure(got == ("InvalidRequest", "Invalid Name value for Location configuration."), $"a name ending in {Py.Repr(home)} created in {Py.Repr(other)} answered {S3Fidelity.Repr(got)}");

        // Effect absent: no bucket under the refused name exists.
        var missing = await S3Fidelity.ClientError(() => bucketOps.HeadBucketAsync(new Amazon.S3.Model.HeadBucketRequest { BucketName = mismatched }), "the call was expected to be refused but returned a success");
        Ensure(missing.Code == "404", $"HeadBucket on the refused name answered {S3Fidelity.Repr(missing)}");
        Ensure((await Listed(bucketOps, mismatched.Split("--")[0])).Count == 0, "ListDirectoryBuckets shows a bucket under the refused name");

        // Positive control: the bucket whose suffix matches its location exists and answers.
        await bucketOps.HeadBucketAsync(new Amazon.S3.Model.HeadBucketRequest { BucketName = $"{bse}--{home}--x-s3" });
        Ensure((await Listed(bucketOps, bse)).SequenceEqual([$"{bse}--{home}--x-s3"]), "the bucket created with a matching zone suffix is not listed");
    }

    private static async Task<List<string>> Listed(IAmazonS3 s3, string bse) =>
        [.. (await S3Fidelity.DirectoryBucketNames(s3)).Where(n => n.StartsWith($"{bse}--", StringComparison.Ordinal)).Order(StringComparer.Ordinal)];
}
