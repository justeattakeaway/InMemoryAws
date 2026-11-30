// Translated from behavioral/s3/check_directory_bucket_config_on_name_without_x_s3_suffix_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-config-on-name-without-x-s3-suffix-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketConfigOnNameWithoutXS3SuffixRejected
{
    /// <summary>
    /// A Directory bucket configuration sent for a name lacking the --zone-id--x-s3 suffix is
    /// refused and creates nothing; the same base with the suffix becomes a directory bucket.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-config-on-name-without-x-s3-suffix-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3Control;
        var zoneIds = S3Fidelity.AvailabilityZoneIds(ctx).Order(StringComparer.Ordinal).ToList();
        Ensure(zoneIds.Count > 0, "the region lists no available zone");
        var baseName = FidelityContext.UniqueName("sim2real-dirsfx-").ToLowerInvariant().TrimEnd('-');

        // Not every zone serves directory buckets: take the first that accepts one.
        string? home = null;
        var refusals = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var zoneId in zoneIds)
        {
            var name = $"{baseName}--{zoneId}--x-s3";
            var error = await FidelityContext.CaptureError(() => S3Fidelity.CreateDirectoryBucketRaw(s3, name, S3Fidelity.DirectoryConfiguration(zoneId)));
            if (error is not null)
            {
                refusals[zoneId] = error.Code;
                continue;
            }

            ctx.OnCleanup(S3Fidelity.DeleteBucketTeardown(s3, name));
            home = zoneId;
            break;
        }

        Ensure(home is not null, $"no zone accepted a directory bucket: {Py.Repr(refusals)}");

        var bare = $"{baseName}-plain";
        var refused = await FidelityContext.CaptureError(() => S3Fidelity.CreateDirectoryBucketRaw(s3, bare, S3Fidelity.DirectoryConfiguration(home)));
        if (refused is null)
        {
            ctx.OnCleanup(S3Fidelity.DeleteBucketTeardown(s3, bare));
            throw Fail($"creating {Py.Repr(bare)} in zone {Py.Repr(home)} was accepted");
        }

        var got = (refused.Code, refused.Message);
        Ensure(
            got == ("MalformedXML", "The XML you provided was not well-formed or did not validate against our published schema"),
            $"a Directory configuration for the unsuffixed name {Py.Repr(bare)} answered {S3Fidelity.Repr(got)}");
        var (missing, _) = S3Fidelity.Botocore(await S3Fidelity.Error(
            () => s3.HeadBucketAsync(new HeadBucketRequest { BucketName = bare }),
            $"HeadBucket found {Py.Repr(bare)}"));
        Ensure(missing == "404", $"HeadBucket on the refused name {Py.Repr(bare)} answered {Py.Repr(missing)}");
        Ensure(!(await S3Fidelity.DirectoryBucketNames(s3)).Contains(bare), $"the refused name {Py.Repr(bare)} is listed");

        // The legal neighbour: the same name with its zone suffix.
        var fixedName = $"{bare}--{home}--x-s3";
        await S3Fidelity.CreateDirectoryBucketRaw(s3, fixedName, S3Fidelity.DirectoryConfiguration(home));
        ctx.OnCleanup(S3Fidelity.DeleteBucketTeardown(s3, fixedName));
        // Poll ListDirectoryBuckets until it names the bucket; listing may trail the create.
        var listed = await S3Fidelity.DirectoryBucketNamesUntil(s3, names => names.Contains(fixedName), Math.Max(10.0, Math.Min(60.0, ctx.TimeLeftSeconds - 60.0)));
        Ensure(listed.Contains(fixedName), $"ListDirectoryBuckets never listed {Py.Repr(fixedName)}");
    }
}
