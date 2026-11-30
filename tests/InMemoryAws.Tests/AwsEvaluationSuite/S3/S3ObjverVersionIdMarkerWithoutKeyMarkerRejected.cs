// Translated from behavioral/s3/check_s3_objver_version_id_marker_without_key_marker_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3ObjVerEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-objver-version-id-marker-without-key-marker-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3ObjverVersionIdMarkerWithoutKeyMarkerRejected
{
    /// <summary>
    /// ListObjectVersions rejects a lone VersionIdMarker but accepts a lone KeyMarker.
    ///
    /// The version cursor is a (key, version) PAIR; a version id alone does not locate a position, so S3
    /// refuses it outright, while a key alone unambiguously does and is accepted.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-objver-version-id-marker-without-key-marker-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await NewVersionedBucket(ctx, "sim2real-scn-objver-vmk-", tags: [("sim2real-behav", "true")]);
        var puts = await SeedEstate(ctx, bucket);

        var (code, status, message) = await S3Fidelity.BotoError(() => s3.ListVersionsAsync(new ListVersionsRequest
        {
            BucketName = bucket,
            VersionIdMarker = puts.Archive.VersionId,
        }));
        Ensure(
            (code, status) == ("InvalidArgument", 400),
            $"a VersionIdMarker without a KeyMarker must be refused InvalidArgument/400; got {Py.Repr((code, status))}");
        Ensure(
            message == VersionIdMarkerWithoutKeyMarkerMessage,
            $"expected message {Py.Repr(VersionIdMarkerWithoutKeyMarkerMessage)}; got {Py.Repr(message)}");
        var resumed = await s3.ListVersionsAsync(new ListVersionsRequest
        {
            BucketName = bucket,
            KeyMarker = ArchiveKey,
            VersionIdMarker = puts.Archive.VersionId,
        });
        var keys = Entries(resumed);
        Ensure(
            keys.SequenceEqual([(ProdKey, puts.Prod.VersionId)]),
            $"positive control: resuming after (archive_data.txt, its version) yields only prod_data.txt; got {Py.Repr(keys)}");

        // The asymmetric neighbour: a lone KeyMarker (no VersionIdMarker) names a complete resume
        // position by itself, so S3 accepts it where a lone VersionIdMarker is refused above.
        var byKeyAlone = await s3.ListVersionsAsync(new ListVersionsRequest { BucketName = bucket, KeyMarker = ArchiveKey });
        var keysAlone = Entries(byKeyAlone);
        Ensure(
            keysAlone.SequenceEqual([(ProdKey, puts.Prod.VersionId)]),
            $"a lone KeyMarker must be accepted and resume after {Py.Repr(ArchiveKey)}; got {Py.Repr(keysAlone)}");
    }

    private const string VersionIdMarkerWithoutKeyMarkerMessage = "A version-id marker cannot be specified without a key marker.";

    /// <summary><c>[(v["Key"], v["VersionId"]) for v in resp.get("Versions") or []]</c>: versions only, not delete markers.</summary>
    private static List<(string, string)> Entries(ListVersionsResponse response) =>
        [.. (response.Versions ?? []).Where(v => v.IsDeleteMarker != true).Select(v => (v.Key, v.VersionId))];
}
