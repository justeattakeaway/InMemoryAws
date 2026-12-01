// Translated from behavioral/s3/check_unversioned_delete_leaves_no_version_to_recover.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.unversioned-delete-leaves-no-version-to-recover</summary>
[Category("AwsEvaluationSuite")]
public sealed class UnversionedDeleteLeavesNoVersionToRecover
{
    private const string Check = "unversioned-delete-leaves-no-version-to-recover";
    private const string Unexpected = "the call was expected to be refused but succeeded";

    /// <summary>
    /// Deleting from a bucket without versioning removes the object for good: no version or marker.
    /// The same delete in a versioned twin leaves a marker and a readable prior version.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/DeletingObjects.html
    /// </summary>
    [Test]
    [DisplayName("s3.unversioned-delete-leaves-no-version-to-recover")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var plain = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-behav-delp-");
        var kept = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-behav-delv-");
        await S3Fidelity.SetVersioning(s3, kept, VersionStatus.Enabled);
        var state = await S3Fidelity.VersioningStatus(s3, kept);
        Ensure(state == "Enabled", $"the twin bucket's versioning reads {Py.Repr(state)}, not 'Enabled'");

        const string key = "reports/q3.csv";
        var body = "region,total\nwest,42\n"u8.ToArray();
        await Put(s3, plain, key, body);
        var putKept = await Put(s3, kept, key, body);
        var keptVersion = putKept.VersionId;
        Ensure(!string.IsNullOrEmpty(keptVersion), "a write to the versioned twin returned no VersionId");

        var gone = await s3.DeleteObjectAsync(plain, key);
        Ensure(
            gone.DeleteMarker is null && gone.VersionId is null,
            $"deleting from the unversioned bucket reported DeleteMarker={Py.Repr(gone.DeleteMarker)} VersionId={Py.Repr(gone.VersionId)}; expected neither");
        var got = await S3Fidelity.ErrorPair(() => s3.GetObjectAsync(plain, key), Unexpected);
        Ensure(got == ("NoSuchKey", "The specified key does not exist."), $"reading the deleted key from the unversioned bucket answered {S3Fidelity.Repr(got)}");
        got = await S3Fidelity.ErrorPair(() => s3.GetObjectAsync(new GetObjectRequest { BucketName = plain, Key = key, VersionId = "null" }), Unexpected);
        Ensure(
            got == ("NoSuchVersion", "The specified version does not exist."),
            $"reading the deleted key's null version from the unversioned bucket answered {S3Fidelity.Repr(got)}");
        var versions = await S3Fidelity.Versions(s3, plain, key);
        var markers = await S3Fidelity.DeleteMarkers(s3, plain, key);
        Ensure(
            versions.Count == 0 && markers.Count == 0,
            $"the unversioned bucket still lists {versions.Count} version(s) and {markers.Count} delete marker(s) for the deleted key");

        var marked = await s3.DeleteObjectAsync(kept, key);
        Ensure(marked.DeleteMarker == "true", $"deleting from the versioned twin reported DeleteMarker={Py.Repr(marked.DeleteMarker)}");
        got = await S3Fidelity.ErrorPair(() => s3.GetObjectAsync(kept, key), Unexpected);
        Ensure(got == ("NoSuchKey", "The specified key does not exist."), $"a plain read of the key behind the twin's delete marker answered {S3Fidelity.Repr(got)}");
        using (var priorResponse = await s3.GetObjectAsync(new GetObjectRequest { BucketName = kept, Key = key, VersionId = keptVersion }))
        {
            var prior = await S3Fidelity.ReadBody(priorResponse);
            Ensure(prior.AsSpan().SequenceEqual(body), $"the twin's prior version reads {Py.Repr(prior)}, expected {Py.Repr(body)}");
        }

        versions = await S3Fidelity.Versions(s3, kept, key);
        markers = await S3Fidelity.DeleteMarkers(s3, kept, key);
        Ensure(
            versions.Select(v => v.VersionId).SequenceEqual([keptVersion]) && markers.Count == 1,
            $"the twin lists {versions.Count} version(s) and {markers.Count} delete marker(s); expected its one written version and one marker");
    }

    private static Task<PutObjectResponse> Put(IAmazonS3 s3, string bucket, string key, byte[] body) =>
        s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(body) });
}
