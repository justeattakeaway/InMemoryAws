// Translated from behavioral/s3/check_mbes_versionless_delete_of_a_missing_key_still_writes_a_marker.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3MbesEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.mbes-versionless-delete-of-a-missing-key-still-writes-a-marker</summary>
[Category("AwsEvaluationSuite")]
public sealed class MbesVersionlessDeleteOfAMissingKeyStillWritesAMarker
{
    /// <summary>
    /// In a versioned bucket, deleting a key that never existed writes a marker — every time.
    ///
    /// Each versionless delete reports DeleteMarker true with a fresh marker id, so a loop of plain
    /// deletes never empties the version listing; only deletes by (Key, VersionId) converge.
    /// </summary>
    [Test]
    [DisplayName("s3.mbes-versionless-delete-of-a-missing-key-still-writes-a-marker")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await Bucket(ctx, "analytics");
        const string key = "never-written.txt";
        Ensure((await Entries(s3, bucket)).Count == 0, "the fresh bucket must start with no history");

        var ids = new List<string>();
        for (var i = 0; i < 2; i++)
        {
            var output = await S3Fidelity.DeleteKeys(s3, bucket, [key]);
            var deleted = output.DeletedObjects ?? [];
            Ensure(
                deleted.Count == 1 && deleted[0].DeleteMarker == true,
                $"a versionless delete of a missing key must report a new marker; got {Py.Repr(deleted.Select(d => (d.Key, d.DeleteMarker, d.DeleteMarkerVersionId)).ToList())}");
            ids.Add(deleted[0].DeleteMarkerVersionId);
        }

        Ensure(ids[0] != ids[1] && !ids.Contains("null"), $"each delete must mint its own marker id; got {Py.Repr(ids)}");

        var entries = await Entries(s3, bucket);
        Ensure(
            entries.Select(e => (e.Kind, e.Key)).SequenceEqual([("marker", key), ("marker", key)]),
            $"the bucket must now hold two markers for the key and no versions; got {Repr(entries)}");
        Ensure(
            entries.Select(e => e.VersionId).SequenceEqual([ids[1], ids[0]]) && entries.Select(e => e.IsLatest).SequenceEqual([true, false]),
            $"the newer marker must list first and be the only latest; got {Repr(entries)}");
    }
}
