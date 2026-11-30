// Translated from behavioral/s3/check_mbes_version_purge_loop_leaves_no_versions_or_markers.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3MbesEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.mbes-version-purge-loop-leaves-no-versions-or-markers</summary>
[Category("AwsEvaluationSuite")]
public sealed class MbesVersionPurgeLoopLeavesNoVersionsOrMarkers
{
    /// <summary>
    /// A loop that lists versions, deletes them by id and repeats converges to empty: a bucket
    /// holding current versions, noncurrent versions and a delete marker must, after one round of
    /// Quiet deletes, list neither `Versions` nor `DeleteMarkers`, and the bucket is then deletable.
    /// </summary>
    [Test]
    [DisplayName("s3.mbes-version-purge-loop-leaves-no-versions-or-markers")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await Bucket(ctx, "logs");
        var service = Service(bucket);
        string k1 = $"{service}-file1.txt", k2 = $"{service}-file2.txt";
        await Put(s3, bucket, k1, File1);
        await Put(s3, bucket, k1, File2); // k1 now has a noncurrent version
        await Put(s3, bucket, k2, File2);
        await s3.DeleteObjectAsync(bucket, k2); // k2 now has a marker over its version

        var before = await Entries(s3, bucket);
        Ensure(
            before.Select(e => (e.Kind, e.Key)).OrderBy(e => e.Kind, StringComparer.Ordinal).ThenBy(e => e.Key, StringComparer.Ordinal)
                .SequenceEqual([("marker", k2), ("version", k1), ("version", k1), ("version", k2)]),
            $"the built history must be two k1 versions, one k2 version and one k2 marker; got {Repr(before)}");

        var rounds = 0;
        while (true)
        {
            var resp = await s3.ListVersionsAsync(new ListVersionsRequest { BucketName = bucket });
            var all = resp.Versions ?? [];
            var objs = all.Where(v => v.IsDeleteMarker != true).Concat(all.Where(v => v.IsDeleteMarker == true))
                .Select(v => new KeyVersion { Key = v.Key, VersionId = v.VersionId }).ToList();
            if (objs.Count == 0)
            {
                break;
            }

            rounds++;
            Ensure(rounds <= 3, $"the purge loop must converge; round {rounds} still lists {Py.Repr(objs.Select(o => (o.Key, o.VersionId)).ToList())}");
            var output = await S3Fidelity.DeleteKeys(s3, bucket, objs, quiet: true);
            Ensure(
                (output.DeletedObjects ?? []).Count == 0 && (output.DeleteErrors ?? []).Count == 0,
                $"a Quiet delete with no failures must report neither Deleted nor Errors; got Deleted={Py.Repr((output.DeletedObjects ?? []).Select(d => d.Key).ToList())} Errors={S3Fidelity.DeleteErrorsRepr(output)}");
        }

        Ensure(rounds == 1, $"four entries fit one page, so one round must purge them; took {rounds}");

        var final = await s3.ListVersionsAsync(new ListVersionsRequest { BucketName = bucket });
        Ensure(
            (final.Versions ?? []).Count == 0,
            $"a purged bucket must OMIT both Versions and DeleteMarkers; got {Py.Repr((final.Versions ?? []).Select(v => (v.Key, v.VersionId)).ToList())}");
        await s3.DeleteBucketAsync(bucket);
        var gone = await Error(() => s3.ListVersionsAsync(new ListVersionsRequest { BucketName = bucket }));
        Ensure(
            gone == ("NoSuchBucket", 404, NoSuchBucketMessage),
            $"a purged bucket must be deletable, after which listing its versions is NoSuchBucket; got {Py.Repr(gone)} instead of ('NoSuchBucket', 404, {Py.Repr(NoSuchBucketMessage)})");
    }
}
