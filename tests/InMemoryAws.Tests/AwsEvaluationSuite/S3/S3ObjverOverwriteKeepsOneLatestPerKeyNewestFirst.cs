// Translated from behavioral/s3/check_s3_objver_overwrite_keeps_one_latest_per_key_newest_first.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3ObjVerEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-objver-overwrite-keeps-one-latest-per-key-newest-first</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3ObjverOverwriteKeepsOneLatestPerKeyNewestFirst
{
    /// <summary>
    /// An overwrite adds a version: exactly one IsLatest per key, newest first within a key.
    ///
    /// The listing's derived size must come from the IsLatest version's own bytes, not an older one.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-objver-overwrite-keeps-one-latest-per-key-newest-first")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await NewVersionedBucket(ctx, "sim2real-scn-objver-ovw-");
        var puts = await SeedEstate(ctx, bucket);
        // The overwrite must land in a LATER server-second than archive_data.txt, or the two tie on
        // LastModified and "most recently modified" stops being decidable (measured: an unbarriered
        // overwrite tied and max() returned the key listed first).
        await S3Fidelity.AfterSecond(ctx, bucket, await S3Fidelity.LastModified(s3, bucket, ArchiveKey, puts.Archive.VersionId), ClockDeadlineSeconds);
        var body2 = "v2 production data"u8.ToArray();
        var second = await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = ProdKey, InputStream = new MemoryStream(body2) });

        var (versions, markers) = await S3Fidelity.AllVersions(s3, bucket);
        Ensure(markers.Count == 0, $"no delete happened, so there are no delete markers; got {Py.Repr(markers.Select(m => (m.Key, m.VersionId)).ToList())}");
        var order = versions.Select(v => (v.Key, v.VersionId, v.IsLatest)).ToList();
        var want = new List<(string, string, bool?)>
        {
            (ArchiveKey, puts.Archive.VersionId, true),
            (ProdKey, second.VersionId, true),
            (ProdKey, puts.Prod.VersionId, false),
        };
        Ensure(
            order.SequenceEqual(want),
            "the listing must be keys ascending, each key's versions NEWEST first, with IsLatest only on "
            + $"the newest; got {Py.Repr(order)}, want {Py.Repr(want)}");
        var prodNow = versions.Where(v => v.Key == ProdKey && v.IsLatest == true).Select(v => v.Size).ToList();
        Ensure(
            prodNow.SequenceEqual([body2.Length]),
            $"the IsLatest version of prod_data.txt is the overwrite, {body2.Length} bytes; got {Py.Repr(prodNow)}");
        var newest = versions.Where(v => v.IsLatest == true).MaxBy(v => S3Fidelity.Utc(v.LastModified))!;
        Ensure(
            newest.Key == ProdKey,
            $"after the overwrite prod_data.txt is the most recently modified object; got {Py.Repr(newest.Key)}");
    }
}
