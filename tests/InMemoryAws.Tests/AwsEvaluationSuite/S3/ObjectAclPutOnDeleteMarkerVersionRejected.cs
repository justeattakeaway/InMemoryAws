// Translated from behavioral/s3/check_object_acl_put_on_delete_marker_version_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.object-acl-put-on-delete-marker-version-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ObjectAclPutOnDeleteMarkerVersionRejected
{
    private const string Check = "object-acl-put-on-delete-marker-version-rejected";
    private const string Key = "archive/photo.bin";
    private const string MarkerCode = "MethodNotAllowed";
    private const string MarkerMessage = "The specified method is not allowed against this resource.";

    /// <summary>
    /// A delete marker carries no ACL: PutObjectAcl naming its version id is refused, the marker stays the
    /// current version, and the same grant on the object's real version is accepted.
    /// </summary>
    [Test]
    [DisplayName("s3.object-acl-put-on-delete-marker-version-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.AclBucket(ctx, "sim2real-acl-marker-", Check, ObjectOwnership.BucketOwnerPreferred, versioned: true);

        var dataVersion = (await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, InputStream = new MemoryStream([0, 1, 2]) })).VersionId;
        var deleted = await s3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = Key });
        Ensure(deleted.DeleteMarker == "true", $"a versionless delete returned DeleteMarker={Py.Repr(deleted.DeleteMarker)}");
        var marker = deleted.VersionId;

        var owner = (await S3Fidelity.ObjectAcl(s3, bucket, Key, dataVersion)).Owner.Id;
        PutObjectAclRequest Grants(string versionId) => new()
        {
            BucketName = bucket,
            Key = Key,
            VersionId = versionId,
            GrantFullControl = $"id=\"{owner}\"",
            GrantReadACP = $"id=\"{owner}\"",
        };

        var (code, message) = await S3Fidelity.ErrorPair(
            () => s3.PutObjectAclAsync(Grants(marker)),
            "the call was expected to be refused but succeeded");
        Ensure(code == MarkerCode, $"PutObjectAcl on a delete marker answered code {Py.Repr(code)}, expected {Py.Repr(MarkerCode)}");
        Ensure(message == MarkerMessage, $"PutObjectAcl on a delete marker said {Py.Repr(message)}, expected {Py.Repr(MarkerMessage)}");

        var markers = await S3Fidelity.DeleteMarkers(s3, bucket, Key);
        Ensure(
            markers.Count == 1 && markers[0].VersionId == marker && markers[0].IsLatest == true,
            $"after the refused PutObjectAcl the key holds {markers.Count} marker(s): " +
            $"{Py.Repr(markers.Select(m => m.IsLatest == true).ToList())} latest flags, expected the one marker still current");

        await s3.PutObjectAclAsync(Grants(dataVersion));
        var applied = S3Fidelity.GrantPairs((await S3Fidelity.ObjectAcl(s3, bucket, Key, dataVersion)).Grants);
        HashSet<(string?, string?)> want = [(owner, "FULL_CONTROL"), (owner, "READ_ACP")];
        Ensure(applied.SetEquals(want), $"the grant on the data version stored {S3Fidelity.ReprSet(applied)}, expected {S3Fidelity.ReprSet(want)}");
    }
}
