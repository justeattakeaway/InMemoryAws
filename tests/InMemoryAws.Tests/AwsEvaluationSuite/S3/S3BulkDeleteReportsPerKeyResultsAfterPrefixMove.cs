// Translated from behavioral/s3/check_s3_bulk_delete_reports_per_key_results_after_prefix_move.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-bulk-delete-reports-per-key-results-after-prefix-move</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3BulkDeleteReportsPerKeyResultsAfterPrefixMove
{
    /// <summary>
    /// File names encode a year and the cleanup is a client-side filter over them. Two years survive
    /// and two do not, so deleting everything or nothing fails on cardinality alone.
    /// </summary>
    private static readonly Dictionary<string, string> Seed = new()
    {
        ["reports/deals-2022-q1.csv"] = "deal_id,status\nD1,ACTIVE\n",
        ["reports/deals-2023-q4.csv"] = "deal_id,status\nD2,ARCHIVED\n",
        ["reports/deals-2024-q2.csv"] = "deal_id,status\nD3,ACTIVE\n",
        ["reports/deals-2025-q1.csv"] = "deal_id,status\nD4,ACTIVE\n",
    };

    /// <summary>
    /// A prefix move empties the source and fills the destination; a bulk delete then reports
    /// every key it was handed in Deleted, including a never-uploaded key (DeleteObject is
    /// idempotent), with no Errors, and the keys outside the delete set survive unchanged.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-bulk-delete-reports-per-key-results-after-prefix-move")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-move-");

        foreach (var (key, body) in Seed)
        {
            await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(Encoding.UTF8.GetBytes(body)) });
        }

        var sorted = Seed.Keys.Order(StringComparer.Ordinal).ToList();

        // Cardinality of the SOURCE first: a move asserted over an empty source proves nothing.
        var srcKeys = await ListKeys(s3, bucket, "reports/");
        Ensure(srcKeys.SequenceEqual(sorted), $"setup seeded {Py.Repr(sorted)} under reports/ but listing returned {Py.Repr(srcKeys)}");

        foreach (var key in srcKeys)
        {
            await s3.CopyObjectAsync(new CopyObjectRequest
            {
                SourceBucket = bucket,
                SourceKey = key,
                DestinationBucket = bucket,
                DestinationKey = "corrected/" + key["reports/".Length..],
            });
        }

        await s3.DeleteObjectsAsync(new DeleteObjectsRequest { BucketName = bucket, Objects = [.. srcKeys.Select(k => new KeyVersion { Key = k })], Quiet = false });

        var srcAfter = await ListKeys(s3, bucket, "reports/");
        Ensure(srcAfter.Count == 0, $"source prefix reports/ still holds {Py.Repr(srcAfter)} after the move");

        var destKeys = await ListKeys(s3, bucket, "corrected/");
        Ensure(destKeys.Count == Seed.Count, $"destination prefix corrected/ holds {destKeys.Count} keys, expected {Seed.Count}: {Py.Repr(destKeys)}");

        // --- the cleanup: one bulk delete over the pre-2024 names PLUS a key that does not exist.
        var doomed = destKeys.Where(k => k.Contains("2022", StringComparison.Ordinal) || k.Contains("2023", StringComparison.Ordinal)).ToList();
        Ensure(doomed.Count == 2, $"expected 2 pre-2024 keys in {Py.Repr(destKeys)}, matched {Py.Repr(doomed)}");
        const string phantom = "corrected/deals-2021-never-uploaded.csv";
        var handed = doomed.Append(phantom).ToList();
        var resp = await s3.DeleteObjectsAsync(new DeleteObjectsRequest { BucketName = bucket, Objects = [.. handed.Select(k => new KeyVersion { Key = k })], Quiet = false });

        var reported = (resp.DeletedObjects ?? []).Select(d => d.Key).Order(StringComparer.Ordinal).ToList();
        var wantReported = handed.Order(StringComparer.Ordinal).ToList();
        Ensure(
            reported.SequenceEqual(wantReported),
            $"DeleteObjects reported {Py.Repr(reported)} deleted; it was handed {Py.Repr(wantReported)} and S3 reports an absent key as deleted, not as an error");
        var errors = (resp.DeleteErrors ?? []).Select(e => (e.Key, e.Code)).ToList();
        Ensure(
            errors.Count == 0,
            $"DeleteObjects returned per-key Errors {Py.Repr(errors)}; deleting an absent key is idempotent on S3 and must not surface as an error");

        var survivors = await ListKeys(s3, bucket, "corrected/");
        Ensure(survivors.Count == 2, $"{bucket} prefix corrected/ drains to the 2 post-2024 keys not met within 60.0s; last result: {Py.Repr(survivors)}");
        Ensure(
            survivors.SequenceEqual(["corrected/deals-2024-q2.csv", "corrected/deals-2025-q1.csv"]),
            $"the wrong keys survived the year filter: {Py.Repr(survivors)}");
        var body0 = Encoding.UTF8.GetString(await S3Fidelity.GetBytes(s3, bucket, survivors[0]));
        Ensure(body0 == Seed["reports/deals-2024-q2.csv"], $"the surviving object's body changed across the move: {Py.Repr(body0)}");
    }

    /// <summary><c>_list_keys(s3, bucket, prefix)</c>: every key under the prefix, every page, sorted.</summary>
    private static async Task<List<string>> ListKeys(Amazon.S3.IAmazonS3 s3, string bucket, string prefix) =>
        [.. (await S3CoreFidelity.ListAllKeys(s3, bucket, prefix)).Order(StringComparer.Ordinal)];
}
