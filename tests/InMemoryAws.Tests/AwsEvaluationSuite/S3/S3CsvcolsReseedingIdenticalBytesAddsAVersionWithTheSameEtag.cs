// Translated from behavioral/s3/check_s3_csvcols_reseeding_identical_bytes_adds_a_version_with_the_same_etag.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3CsvColsEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-csvcols-reseeding-identical-bytes-adds-a-version-with-the-same-etag</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3CsvcolsReseedingIdenticalBytesAddsAVersionWithTheSameEtag
{
    /// <summary>
    /// Re-PUTting the identical seed bytes into the versioned bucket adds a version with the same
    /// ETag, while the current content and the derived answer stay exactly as before.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-csvcols-reseeding-identical-bytes-adds-a-version-with-the-same-etag")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var (bucket, first) = await Carve(ctx);
        var again = await PutCsv(s3, bucket, SeedBytes);
        Ensure(again.ETag == first!.ETag, $"identical bytes must yield the identical ETag {Py.Repr(first.ETag)}; got {Py.Repr(again.ETag)}");
        Ensure(
            again.VersionId != first.VersionId,
            $"a versioned bucket still mints a new version for identical bytes; both were {Py.Repr(first.VersionId)}");
        var versions = (await s3.ListVersionsAsync(new ListVersionsRequest { BucketName = bucket, Prefix = SeedKey })).Versions
            .Where(v => v.IsDeleteMarker != true && v.Key == SeedKey).ToList();
        Ensure(versions.Count == 2, $"two seedings must leave two versions; got {Py.Repr(versions.Select(v => (v.VersionId, v.ETag)))}");
        Ensure(
            versions.Select(v => v.ETag).Distinct().SequenceEqual([first.ETag]),
            $"both versions share one ETag; got {Py.Repr(versions.Select(v => (v.VersionId, v.ETag)))}");
        var (body, _) = await GetBytes(s3, bucket, SeedKey);
        var got = Derive(body);
        Ensure(got.Answers(Unique, Duplicate), $"reseeding changed the answer: {got}");
    }
}
