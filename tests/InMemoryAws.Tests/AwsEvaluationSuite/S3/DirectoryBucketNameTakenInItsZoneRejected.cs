// Translated from behavioral/s3/check_directory_bucket_name_taken_in_its_zone_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-name-taken-in-its-zone-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketNameTakenInItsZoneRejected
{
    /// <summary>
    /// Re-creating a directory bucket you already own in its zone is refused with
    /// BucketAlreadyOwnedByYou, while the same base name in a second zone creates a separate bucket.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-name-taken-in-its-zone-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var zones = S3Fidelity.ExpressZoneIds[ctx.Region];
        var bucketOps = ctx.S3Control;

        var bse = FidelityContext.UniqueName("sim2real-dbname-");
        var created = new List<(string Zone, string Name)>();
        var refused = new List<string>();
        foreach (var zone in zones)
        {
            if (created.Count == 2)
            {
                break;
            }

            var name = $"{bse}--{zone}--x-s3";
            var error = await FidelityContext.CaptureError(() => S3Fidelity.CreateDirectoryBucketRaw(bucketOps, name, zone));
            if (error is not null)
            {
                refused.Add($"({Py.Repr(zone)}, {Py.Repr(error.Code)})");
                continue;
            }

            ctx.OnCleanup(S3Fidelity.DeleteBucketTeardown(bucketOps, name));
            created.Add((zone, name));
        }

        Ensure(created.Count == 2, $"two zones in {Py.Repr(ctx.Region)} are needed; created {created.Count}, refused [{string.Join(", ", refused)}]");
        var ((firstZone, first), (_, second)) = (created[0], created[1]);
        List<string> both = [.. new[] { first, second }.Order(StringComparer.Ordinal)];

        // The base name was free in the second zone although the first zone already held it.
        var clock = FidelityTime.StartNew();
        List<string> listed;
        while (true)
        {
            listed = await Listed(bucketOps, bse);
            if (listed.SequenceEqual(both) || clock.Elapsed.TotalSeconds > 60.0 || ctx.TimeLeftSeconds < 30.0)
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        Ensure(listed.SequenceEqual(both), $"ListDirectoryBuckets showed {listed.Count} of the 2 buckets sharing one base name");

        // The same full name in the same zone is already taken.
        var got = await S3Fidelity.ClientError(() => S3Fidelity.CreateDirectoryBucketRaw(bucketOps, first, firstZone), "the call was expected to be refused but returned a success");
        Ensure(
            got == ("BucketAlreadyOwnedByYou", "Your previous request to create the named bucket succeeded and you already own it."),
            $"re-creating a directory bucket in its own zone answered {S3Fidelity.Repr(got)}");

        // The refusal left both buckets in place and usable.
        Ensure((await Listed(bucketOps, bse)).SequenceEqual(both), "the refused create changed which buckets sharing the base name are listed");
        foreach (var name in new[] { first, second })
        {
            await bucketOps.HeadBucketAsync(new HeadBucketRequest { BucketName = name });
        }
    }

    private static async Task<List<string>> Listed(IAmazonS3 s3, string bse) =>
        [.. (await S3Fidelity.DirectoryBucketNames(s3)).Where(n => n.StartsWith($"{bse}--", StringComparison.Ordinal)).Order(StringComparer.Ordinal)];
}
