// Translated from behavioral/s3/check_mbes_version_id_marker_without_key_marker_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3MbesEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.mbes-version-id-marker-without-key-marker-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class MbesVersionIdMarkerWithoutKeyMarkerRejected
{
    /// <summary>
    /// ListObjectVersions rejects an orphaned VersionIdMarker, and does so before bucket existence.
    ///
    /// The pairing check runs even against a bucket that was never created, so a stale marker gets the
    /// same refusal regardless. The positive control resumes with the SAME version id plus its key.
    /// </summary>
    [Test]
    [DisplayName("s3.mbes-version-id-marker-without-key-marker-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await Bucket(ctx, "logs");
        var service = Service(bucket);
        var key = $"{service}-file1.txt";
        await Put(s3, bucket, key, File1);
        await Put(s3, bucket, key, File2);
        var first = await s3.ListVersionsAsync(new ListVersionsRequest { BucketName = bucket, MaxKeys = 1 });
        Ensure(first.IsTruncated == true, $"two versions at MaxKeys=1 must truncate; got IsTruncated={Py.Repr(first.IsTruncated)}");
        var vidMarker = first.NextVersionIdMarker;

        async Task<(string? Code, string? Message, int Status, string? ArgumentName)> OrphanedMarkerError(string targetBucket)
        {
            var (code, status, message) = await S3Fidelity.BotoError(
                () => s3.ListVersionsAsync(new ListVersionsRequest { BucketName = targetBucket, VersionIdMarker = vidMarker }),
                "a VersionIdMarker without a KeyMarker must be rejected");
            // botocore keeps the error document's ArgumentName; read the same request off the wire.
            var argumentName = await S3CoreFidelity.RawErrorDetail(
                ctx, HttpMethod.Get, $"{targetBucket}?versions&version-id-marker={Uri.EscapeDataString(vidMarker)}", null, "ArgumentName");
            return (code, message, status, argumentName);
        }

        const string wantMessage = "A version-id marker cannot be specified without a key marker.";
        var err = await OrphanedMarkerError(bucket);
        Ensure(
            (err.Code, err.Message, err.Status) == ("InvalidArgument", wantMessage, 400),
            $"the orphaned marker must be InvalidArgument/400 with the exact message {Py.Repr(wantMessage)}; got {Py.Repr((err.Code, err.Message, err.Status))}");
        Ensure(err.ArgumentName == "version-id-marker", $"the error must name the offending argument; got {Py.Repr(err.ArgumentName)}");

        var absentBucket = FidelityContext.UniqueName("sim2real-mbes-absent-");
        var errAbsent = await OrphanedMarkerError(absentBucket);
        Ensure(
            (errAbsent.Code, errAbsent.Status) == ("InvalidArgument", 400),
            $"marker-pairing validation must run before bucket existence, so a never-created bucket still gets InvalidArgument/400 rather than NoSuchBucket/404; got {Py.Repr((errAbsent.Code, errAbsent.Status))}");
        Ensure(
            errAbsent.Message == err.Message && errAbsent.ArgumentName == "version-id-marker",
            $"the ordering gives the identical refusal regardless of the bucket's existence; got {Py.Repr(errAbsent)} vs the existing-bucket refusal {Py.Repr(err)}");

        // Positive control: the paired form resumes after the first page.
        var rest = await s3.ListVersionsAsync(new ListVersionsRequest { BucketName = bucket, KeyMarker = first.NextKeyMarker, VersionIdMarker = vidMarker });
        var got = (rest.Versions ?? []).Where(v => v.IsDeleteMarker != true).Select(v => v.VersionId).ToList();
        var allIds = (await Entries(s3, bucket)).Select(e => e.VersionId).ToList();
        Ensure(got.SequenceEqual(allIds.Skip(1)), $"the resumed page must hold the versions after the marker {Py.Repr(allIds.Skip(1).ToList())}; got {Py.Repr(got)}");
    }
}
