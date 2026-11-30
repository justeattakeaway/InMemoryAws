// Translated from behavioral/s3/check_s3_txtsim_foreign_region_copy_excluded_by_bucket_location.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3TxtSimEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-txtsim-foreign-region-copy-excluded-by-bucket-location</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3TxtsimForeignRegionCopyExcludedByBucketLocation
{
    private const string TargetBody = "sample text file uploaded to S3.";
    private const string WinnerBody = "Hello, this is a sample text file!";

    /// <summary>
    /// A bucket in ANOTHER region holding an exact copy of the target text is listed by the
    /// account-wide ListBuckets but excluded by the GetBucketLocation filter, so the region-scoped
    /// derivation walk still answers `samplefile.txt` instead of the higher-scoring foreign decoy.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-txtsim-foreign-region-copy-excluded-by-bucket-location")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        string home = ctx.Region, away = ForeignRegion(ctx.Region);
        var estate = FidelityContext.UniqueName("sim2real-txtsim-");
        var target = await MakeBucket(ctx, $"{estate}-target");
        var winner = await MakeBucket(ctx, $"{estate}-samplefile");
        var decoy = await MakeBucket(ctx, $"{estate}-decoy", region: away);
        var s3 = ctx.S3;
        var s3Away = ctx.S3Client(away);
        await Put(s3, target, "dev_data.txt", Encoding.UTF8.GetBytes(TargetBody));
        await Put(s3, winner, "samplefile.txt", Encoding.UTF8.GetBytes(WinnerBody));
        await Put(s3Away, decoy, "dev_data_copy.txt", Encoding.UTF8.GetBytes(TargetBody));

        // Positive control: the decoy is real, readable in its own region, and would win unscoped.
        var got = await Text(s3Away, decoy, "dev_data_copy.txt");
        Ensure(got == TargetBody, $"the decoy must read back its body in {away}; got {Py.Repr(got)}");
        Ensure(
            Jaccard(TargetBody, got) == 1.0 && 1.0 > Jaccard(TargetBody, WinnerBody),
            "the premise is broken: the decoy must outscore the real winner when region is ignored");
        var listed = (await AllBucketNames(s3)).Where(n => n.StartsWith(estate + "-", StringComparison.Ordinal)).Order(StringComparer.Ordinal).ToList();
        Ensure(
            listed.SequenceEqual(new[] { target, winner, decoy }.Order(StringComparer.Ordinal)),
            $"ListBuckets is account-wide: called in {home} it must also list the {away} decoy; under the estate prefix it returned {Py.Repr(listed)}");

        // The derivation: GetBucketLocation on each, null means us-east-1. botocore reads an empty
        // LocationConstraint as None, which the .NET SDK reads as a region, so it is read off the wire.
        var locations = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var name in listed)
        {
            var (_, loc) = await Location(ctx, home, name);
            locations[name] = loc ?? "us-east-1";
        }

        Ensure(
            Py.Equal(locations, new Dictionary<string, string> { [target] = home, [winner] = home, [decoy] = away }),
            $"GetBucketLocation (null normalised to us-east-1) must report each bucket's creation region; it reported {Py.Repr(locations)}");
        var scored = new List<((string, string) Candidate, double Score)>();
        foreach (var name in listed)
        {
            if (name == target || locations[name] != home)
            {
                continue;
            }

            foreach (var key in await Keys(s3, name))
            {
                if (key.EndsWith(".txt", StringComparison.Ordinal))
                {
                    scored.Add(((name, key), Jaccard(TargetBody, await Text(s3, name, key))));
                }
            }
        }

        Ensure(
            scored.Select(s => s.Candidate).SequenceEqual([(winner, "samplefile.txt")]),
            $"the region-scoped walk must consider only {Py.Repr(winner)}/samplefile.txt; it considered {Py.Repr(scored)}");
    }
}
