// Translated from behavioral/s3/check_directory_bucket_name_over_sixty_three_characters_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-name-over-sixty-three-characters-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketNameOverSixtyThreeCharactersRejected
{
    private const int MaxName = 63;

    /// <summary>Zone IDs that host directory buckets, per Region (S3 Express One Zone Availability Zones).</summary>
    private static readonly Dictionary<string, string> ZonesByRegion = new(StringComparer.Ordinal)
    {
        ["us-east-1"] = "use1-az4",
        ["us-east-2"] = "use2-az1",
        ["us-west-2"] = "usw2-az1",
    };

    /// <summary>
    /// A directory bucket name, its --zone-id--x-s3 suffix included, is at most 63 characters:
    /// a 63-character name is created and listed, and the same name one character longer is refused.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-name-over-sixty-three-characters-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        if (!ZonesByRegion.TryGetValue(ctx.Region, out var zone))
        {
            throw Fail($"no directory-bucket Zone ID is documented here for {Py.Repr(ctx.Region)}");
        }

        var control = ctx.S3Control;
        var stem = FidelityContext.UniqueName("sim2real-dl-");
        var suffix = $"--{zone}--x-s3";

        var atLimit = SizedName(stem, suffix, MaxName);
        var over = SizedName(stem, suffix, MaxName + 1);
        Ensure(atLimit.Length == MaxName && over.Length == MaxName + 1, $"name lengths were {atLimit.Length} and {over.Length}");

        await S3Fidelity.CreateDirectoryBucketRaw(control, atLimit, zone);
        ctx.OnCleanup(S3Fidelity.DeleteBucketTeardown(control, atLimit));
        await control.HeadBucketAsync(new HeadBucketRequest { BucketName = atLimit });

        // Sent raw: the .NET SDK refuses, before sending, a name too long to be a host name.
        var (status, code, message) = await S3Fidelity.CreateDirectoryBucketOnTheWire(ctx, over, zone);
        if (status < 300)
        {
            ctx.OnCleanup(S3Fidelity.DeleteBucketTeardown(control, over, "NoSuchBucket", "InvalidBucketName"));
            throw Fail("the create was expected to be refused but succeeded");
        }

        Ensure(
            (code, message) == ("InvalidBucketName", "The specified bucket is not valid."),
            $"a {over.Length}-character directory bucket name answered {Py.Repr(code)}: {Py.Repr(message)}");

        // A new bucket may list a moment after its create: poll until it does.
        var budget = Math.Max(10.0, Math.Min(60.0, ctx.TimeLeftSeconds - 30.0));
        var clock = FidelityTime.StartNew();
        List<string> listed;
        while (true)
        {
            listed = [.. (await S3Fidelity.DirectoryBucketNames(control)).Where(n => n.StartsWith(stem, StringComparison.Ordinal)).Order(StringComparer.Ordinal)];
            if (listed.SequenceEqual([atLimit]) || clock.Elapsed.TotalSeconds > budget)
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        Ensure(listed.SequenceEqual([atLimit]), $"ListDirectoryBuckets under the run's stem read {Py.Repr(listed)}, expected only the {MaxName}-character name");
    }

    /// <summary><c>_sized_name</c>: the stem padded with digits so that stem + suffix is exactly <paramref name="length"/> characters.</summary>
    private static string SizedName(string stem, string suffix, int length)
    {
        var pad = length - stem.Length - suffix.Length;
        Ensure(pad >= 1, $"the stem {Py.Repr(stem)} leaves no room for a {length}-character name");
        return stem + new string('7', pad) + suffix;
    }
}
