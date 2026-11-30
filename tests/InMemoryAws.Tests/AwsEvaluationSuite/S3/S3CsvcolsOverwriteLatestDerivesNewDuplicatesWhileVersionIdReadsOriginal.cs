// Translated from behavioral/s3/check_s3_csvcols_overwrite_latest_derives_new_duplicates_while_version_id_reads_original.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3CsvColsEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-csvcols-overwrite-latest-derives-new-duplicates-while-version-id-reads-original</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3CsvcolsOverwriteLatestDerivesNewDuplicatesWhileVersionIdReadsOriginal
{
    /// <summary>
    /// After the CSV is overwritten, the latest download derives the new answer while the earlier
    /// VersionId still serves the original bytes, and so the original answer.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-csvcols-overwrite-latest-derives-new-duplicates-while-version-id-reads-original")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var (bucket, first) = await Carve(ctx);
        // The overwrite repeats a product_id, so the derived answer changes in a predictable way.
        byte[] rewrite = [.. SeedBytes, .. "\n        PROD001,Gaming Laptop v2,Gaming,1499.99,5,Refreshed laptop"u8];
        var second = await PutCsv(s3, bucket, rewrite);
        Ensure(
            second.VersionId != first!.VersionId,
            $"an overwrite in a versioned bucket mints a new VersionId; both were {Py.Repr(first.VersionId)}");

        var (latest, meta) = await GetBytes(s3, bucket, SeedKey);
        Ensure(
            meta.VersionId == second.VersionId,
            $"the latest GET must serve the newest version {Py.Repr(second.VersionId)}; got {Py.Repr(meta.VersionId)}");
        var derived = Derive(latest);
        Ensure(
            Py.Equal(derived.Duplicate, new Dictionary<string, string> { ["product_id"] = "PROD001", ["category"] = "Electronics" }),
            $"the overwrite repeats PROD001, so product_id joins category as duplicated; derived {Py.Repr(derived.Duplicate)}");
        Ensure(derived.Unique.SequenceEqual(["name", "price", "stock", "description"]), $"derived unique {Py.Repr(derived.Unique)}");

        var (old, _) = await GetBytes(s3, bucket, SeedKey, r => r.VersionId = first.VersionId);
        Ensure(old.AsSpan().SequenceEqual(SeedBytes), $"the original VersionId must still serve the seed bytes; got {Py.Repr(old[..Math.Min(120, old.Length)])}");
        var orig = Derive(old);
        Ensure(orig.Answers(Unique, Duplicate), $"the original derives {orig}");
    }
}
