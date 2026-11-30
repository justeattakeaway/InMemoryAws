// Translated from behavioral/s3/check_s3_objver_list_versions_of_an_absent_bucket_rejected_nosuchbucket.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3ObjVerEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-objver-list-versions-of-an-absent-bucket-rejected-nosuchbucket</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3ObjverListVersionsOfAnAbsentBucketRejectedNosuchbucket
{
    /// <summary>
    /// ListObjectVersions on an absent bucket is NoSuchBucket/404; marker-pair validation runs first.
    ///
    /// A typo in the bucket name must be a hard 404, not an empty version list read as "no objects" —
    /// unless the request is independently malformed, rejected before S3 even looks for the bucket.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-objver-list-versions-of-an-absent-bucket-rejected-nosuchbucket")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await NewVersionedBucket(ctx, "sim2real-scn-objver-nsb-", tags: [("sim2real-behav", "true")]);
        var puts = await SeedEstate(ctx, bucket);
        var absent = bucket + "-absent";

        var (code, status, message) = await S3Fidelity.BotoError(() => s3.ListVersionsAsync(new ListVersionsRequest { BucketName = absent }));
        Ensure(
            (code, status) == NoSuchBucket,
            $"listing versions of an absent bucket must be NoSuchBucket/404; got {Py.Repr((code, status))}");
        Ensure(message == NoSuchBucketMessage, $"expected message {Py.Repr(NoSuchBucketMessage)}; got {Py.Repr(message)}");

        // The neighbouring edge, confirmed by replay: a VersionIdMarker with no KeyMarker is rejected
        // as InvalidArgument even on an absent bucket, so request-shape validation runs BEFORE the
        // bucket-existence check, not after it.
        var (code2, status2, message2) = await S3Fidelity.BotoError(() => s3.ListVersionsAsync(new ListVersionsRequest
        {
            BucketName = absent,
            VersionIdMarker = puts.Archive.VersionId,
        }));
        Ensure(
            (code2, status2) == ("InvalidArgument", 400),
            $"a dangling VersionIdMarker must be rejected before bucket existence is checked; got {Py.Repr((code2, status2))}");
        Ensure(
            message2 == VersionIdMarkerWithoutKeyMarkerMessage,
            $"expected message {Py.Repr(VersionIdMarkerWithoutKeyMarkerMessage)}; got {Py.Repr(message2)}");

        var vids = (await Latest(s3, bucket)).Select(v => v.VersionId).Order(StringComparer.Ordinal).ToList();
        var want = new[] { puts.Prod.VersionId, puts.Archive.VersionId }.Order(StringComparer.Ordinal).ToList();
        Ensure(vids.SequenceEqual(want), $"positive control: the real bucket lists both current versions; got {Py.Repr(vids)}");
    }

    private static readonly (string, int) NoSuchBucket = ("NoSuchBucket", 404);

    private const string NoSuchBucketMessage = "The specified bucket does not exist";

    private const string VersionIdMarkerWithoutKeyMarkerMessage = "A version-id marker cannot be specified without a key marker.";
}
