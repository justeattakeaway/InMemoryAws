// Translated from behavioral/s3/check_mbes_max_keys_one_walks_versions_newest_first_per_key.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3MbesEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.mbes-max-keys-one-walks-versions-newest-first-per-key</summary>
[Category("AwsEvaluationSuite")]
public sealed class MbesMaxKeysOneWalksVersionsNewestFirstPerKey
{
    /// <summary>
    /// Paging ListObjectVersions with MaxKeys=1 visits every version and marker exactly once.
    ///
    /// Each page holds one entry, the key/version-id markers resume after it, and entries come
    /// key-ascending with each key's entries newest first, ending with IsTruncated false.
    /// </summary>
    [Test]
    [DisplayName("s3.mbes-max-keys-one-walks-versions-newest-first-per-key")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await Bucket(ctx, "backup");
        var service = Service(bucket);
        string k1 = $"{service}-file1.txt", k2 = $"{service}-file2.txt";
        var written = new List<(string Key, string VersionId)>
        {
            (k1, await Put(s3, bucket, k1, File1)),
            (k1, await Put(s3, bucket, k1, File2)),
            (k2, await Put(s3, bucket, k2, File1)),
            (k2, (await s3.DeleteObjectAsync(bucket, k2)).VersionId), // a marker
            (k2, await Put(s3, bucket, k2, File2)),
        };

        var walked = new List<(string Key, string VersionId)>();
        var pages = 0;
        var request = new ListVersionsRequest { BucketName = bucket, MaxKeys = 1 };
        while (true)
        {
            var page = await s3.ListVersionsAsync(request);
            pages++;
            Ensure(pages <= 10, $"five entries must be walked in five pages; still going at {pages}");
            var all = page.Versions ?? [];
            var rows = all.Where(v => v.IsDeleteMarker != true).Concat(all.Where(v => v.IsDeleteMarker == true)).Select(v => (v.Key, v.VersionId)).ToList();
            Ensure(rows.Count == 1, $"MaxKeys=1 must return exactly one entry per page; page {pages} held {Py.Repr(rows)}");
            walked.AddRange(rows);
            if (page.IsTruncated != true)
            {
                break;
            }

            request = new ListVersionsRequest { BucketName = bucket, MaxKeys = 1, KeyMarker = page.NextKeyMarker, VersionIdMarker = page.NextVersionIdMarker };
        }

        Ensure(walked.Count == written.Count && written.Count == 5, $"the walk must visit all five entries once; walked {Py.Repr(walked)}");
        var expected = written.OrderBy(kv => kv.Key, StringComparer.Ordinal).ThenBy(kv => -written.IndexOf(kv)).ToList();
        Ensure(
            walked.SequenceEqual(expected),
            $"entries must come key-ascending and newest-first within a key; expected {Py.Repr(expected)}, walked {Py.Repr(walked)}");
    }
}
