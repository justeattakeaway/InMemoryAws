// Translated from behavioral/s3/check_delete_objects_bypass_still_refuses_a_legal_hold_version_entry.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.delete-objects-bypass-still-refuses-a-legal-hold-version-entry</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteObjectsBypassStillRefusesALegalHoldVersionEntry
{
    private const string Check = "delete-objects-bypass-still-refuses-a-legal-hold-version-entry";

    /// <summary>
    /// A DeleteObjects batch sent with BypassGovernanceRetention deletes a governance-retained
    /// version, a free version and places a marker on a held key, yet refuses only the legal-hold
    /// version entry, by key and version id, until the hold is lifted.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/object-lock-managing.html
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_DeleteObjects.html
    /// </summary>
    [Test]
    [DisplayName("s3.delete-objects-bypass-still-refuses-a-legal-hold-version-entry")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = FidelityContext.UniqueName("sim2real-dolh-");
        var create = S3Fidelity.CreateBucketRequest(ctx, bucket);
        create.ObjectLockEnabledForBucket = true;
        await s3.PutBucketAsync(create);
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDeleteObjectLockBucket(s3, bucket));
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = bucket, TagSet = [new Tag { Key = "sim2real", Value = Check }] });

        const string held = "batch/held.csv";
        const string kept = "batch/retained.csv";
        const string plain = "batch/plain.csv";
        var vHeld = (await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = held, ContentBody = "held,row\n" })).VersionId;
        var vKept = (await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = kept, ContentBody = "retained,row\n" })).VersionId;
        var vPlain = (await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = plain, ContentBody = "plain,row\n" })).VersionId;
        await SetHold(s3, bucket, held, vHeld, ObjectLockLegalHoldStatus.On);
        await s3.PutObjectRetentionAsync(new PutObjectRetentionRequest
        {
            BucketName = bucket,
            Key = kept,
            VersionId = vKept,
            Retention = new ObjectLockRetention { Mode = ObjectLockRetentionMode.Governance, RetainUntilDate = FidelityTime.UtcNow.UtcDateTime.AddDays(1) },
        });
        var hold = await Hold(s3, bucket, held, vHeld);
        Ensure(hold == "ON", $"the hold must read back ON before the batch; got {HoldRepr(hold)}");

        var resp = await S3Fidelity.DeleteKeys(
            s3,
            bucket,
            [new KeyVersion { Key = held }, new KeyVersion { Key = held, VersionId = vHeld }, new KeyVersion { Key = kept, VersionId = vKept }, new KeyVersion { Key = plain, VersionId = vPlain }],
            bypassGovernanceRetention: true);
        var errors = (resp.DeleteErrors ?? []).Select(e => (e.Key, e.VersionId, e.Code, e.Message)).ToList();
        var errorsRepr = "[" + string.Join(", ", errors.Select(e => $"({Py.Repr(e.Key)}, {Py.Repr(e.VersionId)}, {Py.Repr(e.Code)}, {Py.Repr(e.Message)})")) + "]";
        Ensure(errors.Count == 1, $"exactly one entry must be refused; got {errorsRepr}");
        Ensure(errors[0] == (held, vHeld, "AccessDenied", "Access Denied because object protected by object lock."),
            $"exactly the legal-hold version entry must be refused, naming its key and version id; got {errorsRepr}");

        var deleted = resp.DeletedObjects ?? [];
        var deletedRepr = "[" + string.Join(", ", deleted.Select(d =>
            $"{{'Key': {Py.Repr(d.Key)}, 'VersionId': {Py.Repr(d.VersionId)}, 'DeleteMarker': {Py.Repr(d.DeleteMarker)}, 'DeleteMarkerVersionId': {Py.Repr(d.DeleteMarkerVersionId)}}}")) + "]";
        var byVersion = deleted.Where(d => !string.IsNullOrEmpty(d.VersionId)).Select(d => (d.Key, d.VersionId)).Order().ToList();
        Ensure(byVersion.SequenceEqual(new[] { (kept, vKept), (plain, vPlain) }.Order()),
            $"the retained version (bypassed) and the plain version must both be reported deleted; got {deletedRepr}");
        var markers = deleted.Where(d => string.IsNullOrEmpty(d.VersionId)).ToList();
        Ensure(markers.Count == 1 && markers[0].Key == held && markers[0].DeleteMarker == true,
            $"the versionless entry on the held key must be reported as one new delete marker; got {deletedRepr}");
        var markerVid = markers[0].DeleteMarkerVersionId;
        Ensure(!string.IsNullOrEmpty(markerVid) && markerVid != vHeld, $"the new marker must carry its own version id, distinct from the held version; got {Py.Repr(markerVid)}");

        var (vers, marks) = await Versions(s3, bucket);
        Ensure(vers.SequenceEqual([(held, vHeld)]), $"only the legal-hold version may survive the batch; versions left are {Repr(vers)}");
        Ensure(marks.SequenceEqual([(held, markerVid)]), $"the held key must carry exactly the marker the batch reported; markers are {Repr(marks)}");
        hold = await Hold(s3, bucket, held, vHeld);
        Ensure(hold == "ON", $"the refused delete must leave the hold ON; got {HoldRepr(hold)}");

        await SetHold(s3, bucket, held, vHeld, ObjectLockLegalHoldStatus.Off);
        var again = await S3Fidelity.DeleteKeys(s3, bucket, [new KeyVersion { Key = held, VersionId = vHeld }], bypassGovernanceRetention: true);
        Ensure((again.DeleteErrors ?? []).Count == 0, $"with the hold lifted the same entry must not be refused; got {S3Fidelity.DeleteErrorsRepr(again)}");
        var gone = (again.DeletedObjects ?? []).Select(d => (d.Key, (string?)d.VersionId)).ToList();
        Ensure(gone.SequenceEqual([(held, vHeld)]), $"the lifted version must be reported deleted; got {Repr(gone)}");
        (vers, marks) = await Versions(s3, bucket);
        Ensure(vers.Count == 0 && marks.SequenceEqual([(held, markerVid)]), $"after the retry only the marker may remain; versions {Repr(vers)}, markers {Repr(marks)}");
    }

    private static Task<PutObjectLegalHoldResponse> SetHold(IAmazonS3 s3, string bucket, string key, string versionId, ObjectLockLegalHoldStatus status) =>
        s3.PutObjectLegalHoldAsync(new PutObjectLegalHoldRequest { BucketName = bucket, Key = key, VersionId = versionId, LegalHold = new ObjectLockLegalHold { Status = status } });

    private static async Task<string?> Hold(IAmazonS3 s3, string bucket, string key, string versionId) =>
        (await s3.GetObjectLegalHoldAsync(new GetObjectLegalHoldRequest { BucketName = bucket, Key = key, VersionId = versionId })).LegalHold?.Status?.Value;

    private static string HoldRepr(string? status) => $"{{'Status': {Py.Repr(status)}}}";

    /// <summary><c>_versions(s3, bucket)</c>: (versions, delete markers) as sorted (key, version id) pairs.</summary>
    private static async Task<(List<(string Key, string? VersionId)> Versions, List<(string Key, string? VersionId)> Markers)> Versions(IAmazonS3 s3, string bucket)
    {
        var listed = (await s3.ListVersionsAsync(new ListVersionsRequest { BucketName = bucket })).Versions ?? [];
        return (
            [.. listed.Where(v => v.IsDeleteMarker != true).Select(v => (v.Key, (string?)v.VersionId)).Order()],
            [.. listed.Where(v => v.IsDeleteMarker == true).Select(v => (v.Key, (string?)v.VersionId)).Order()]);
    }

    private static string Repr(IEnumerable<(string Key, string? VersionId)> pairs) =>
        "[" + string.Join(", ", pairs.Select(p => $"({Py.Repr(p.Key)}, {Py.Repr(p.VersionId)})")) + "]";
}
