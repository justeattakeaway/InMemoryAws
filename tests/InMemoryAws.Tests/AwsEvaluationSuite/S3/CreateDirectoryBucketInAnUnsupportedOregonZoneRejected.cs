// Translated from behavioral/s3/check_create_directory_bucket_in_an_unsupported_oregon_zone_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.create-directory-bucket-in-an-unsupported-oregon-zone-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateDirectoryBucketInAnUnsupportedOregonZoneRejected
{
    /// <summary>The documented S3 Express One Zone zones of each Region, and a zone of it they exclude.</summary>
    private static readonly Dictionary<string, (string[] Served, string Excluded)> Zones = new(StringComparer.Ordinal)
    {
        ["us-west-2"] = (["usw2-az1", "usw2-az3", "usw2-az4"], "usw2-az2"),
    };

    /// <summary>
    /// A directory bucket in a zone of the Region that S3 Express One Zone does not serve is refused
    /// and never listed, while the same bucket is created in each documented zone of the Region.
    /// </summary>
    [Test]
    [DisplayName("s3.create-directory-bucket-in-an-unsupported-oregon-zone-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        Ensure(Zones.TryGetValue(ctx.Region, out var zones), $"no documented S3 Express One Zone zones for Region {Py.Repr(ctx.Region)}");
        var (served, excluded) = zones;
        var control = ctx.S3Control;
        var baseName = FidelityContext.UniqueName("sim2real-dbz-");

        var made = new HashSet<string>(StringComparer.Ordinal);
        foreach (var zone in served)
        {
            var name = $"{baseName}--{zone}--x-s3";
            await S3Fidelity.CreateDirectoryBucketRaw(control, name, S3Fidelity.DirectoryConfiguration(zone));
            ctx.OnCleanup(S3Fidelity.DeleteBucketTeardown(control, name, "NoSuchBucket"));
            made.Add(name);
        }

        var bad = $"{baseName}--{excluded}--x-s3";
        var (result, error) = await FidelityContext.Capture(
            () => S3Fidelity.CreateDirectoryBucketRaw(control, bad, S3Fidelity.DirectoryConfiguration(excluded)));
        if (error is null)
        {
            ctx.OnCleanup(S3Fidelity.DeleteBucketTeardown(control, bad, "NoSuchBucket"));
            throw Fail($"a directory bucket was created in {excluded}: {Py.Repr(result?.HttpStatusCode.ToString())}");
        }

        var refused = (error.Code, error.Message);
        Ensure(
            refused == ("InvalidBucketName", "The specified bucket is not valid."),
            $"creating a directory bucket in {excluded} answered {S3Fidelity.Repr(refused)}");

        // The run's directory buckets, polled until they equal the ones made or the wait runs out.
        var listed = (await S3Fidelity.DirectoryBucketNamesUntil(
                control,
                names => names.Where(n => n.StartsWith(baseName, StringComparison.Ordinal)).ToHashSet().SetEquals(made),
                Math.Max(10.0, Math.Min(60.0, ctx.TimeLeftSeconds - 60.0))))
            .Where(n => n.StartsWith(baseName, StringComparison.Ordinal))
            .ToHashSet(StringComparer.Ordinal);
        Ensure(
            listed.SetEquals(made),
            $"{listed.Count} directory bucket(s) listed under the run's prefix, expected the " +
            $"{made.Count} in {Py.Repr(served)}; excluded zone listed: {Py.Repr(listed.Any(n => n.Contains(excluded, StringComparison.Ordinal)))}");
    }
}
