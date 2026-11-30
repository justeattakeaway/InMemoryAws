// Translated from behavioral/s3/check_legal_hold_set_at_upload_stays_on_its_own_version.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.legal-hold-set-at-upload-stays-on-its-own-version</summary>
[Category("AwsEvaluationSuite")]
public sealed class LegalHoldSetAtUploadStaysOnItsOwnVersion
{
    private static readonly (string, string) NoLock = ("NoSuchObjectLockConfiguration", "The specified object does not have a ObjectLock configuration");

    /// <summary>
    /// A legal hold set by the PutObject header protects only that version: a later upload of the
    /// key has none, and each later PutObjectLegalHold changes only the version it names.
    /// </summary>
    [Test]
    [DisplayName("s3.legal-hold-set-at-upload-stays-on-its-own-version")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-lhup-", objectLockEnabled: true);
        // The legal holds this check leaves on block the cleanup's deletes; lift them first.
        ctx.OnCleanup(() => LiftHolds(s3, bucket));

        const string key = "contracts/agreement.pdf";
        var first = (await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = key,
            ContentBody = "draft one",
            ObjectLockLegalHoldStatus = ObjectLockLegalHoldStatus.On,
        })).VersionId;
        var second = (await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "draft two" })).VersionId;
        Ensure(first != second, "two uploads of one key in a versioned bucket returned the same VersionId");

        var holdFirst = await Hold(s3, bucket, key, first);
        Ensure(holdFirst == "ON", $"the version uploaded with the header reads hold {{'Status': {Py.Repr(holdFirst)}}}");

        var latest = await s3.GetObjectMetadataAsync(bucket, key);
        Ensure(latest.VersionId == second, "HeadObject without VersionId did not resolve to the newest upload");
        Ensure(
            string.IsNullOrEmpty(latest.ObjectLockLegalHoldStatus?.Value),
            $"the newer upload inherited legal hold {Py.Repr(latest.ObjectLockLegalHoldStatus?.Value)}");
        var got = await S3Fidelity.Error(
            () => s3.GetObjectLegalHoldAsync(new GetObjectLegalHoldRequest { BucketName = bucket, Key = key, VersionId = second }),
            "the call was expected to be refused but returned a hold");
        Ensure((got.Code, got.Message) == NoLock, $"GetObjectLegalHold on the never-held version gave {S3Fidelity.Repr((got.Code, got.Message))}, expected {S3Fidelity.Repr(NoLock)}");

        // Holding the second version and lifting the first must each touch only the version named.
        await PutHold(s3, bucket, key, second, ObjectLockLegalHoldStatus.On);
        await PutHold(s3, bucket, key, first, ObjectLockLegalHoldStatus.Off);
        var reads = new Dictionary<string, string?> { [first] = await Hold(s3, bucket, key, first), [second] = await Hold(s3, bucket, key, second) };
        Ensure(reads[first] == "OFF", $"the lifted version reads hold {{'Status': {Py.Repr(reads[first])}}}");
        Ensure(reads[second] == "ON", $"the newly held version reads hold {{'Status': {Py.Repr(reads[second])}}}");
        var heads = new Dictionary<string, string?>();
        foreach (var vid in new[] { first, second })
        {
            heads[vid] = (await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = key, VersionId = vid })).ObjectLockLegalHoldStatus?.Value;
        }

        Ensure(
            heads[first] == "OFF" && heads[second] == "ON",
            $"HeadObject legal-hold statuses {Py.Repr(heads.Values.Order(StringComparer.Ordinal).ToList())} disagree with GetObjectLegalHold");
        using var body = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key, VersionId = first });
        var bytes = await S3Fidelity.ReadBody(body);
        Ensure(bytes.SequenceEqual("draft one"u8.ToArray()), $"the first version's bytes changed to {Py.Repr(bytes)} across hold changes");
    }

    private static async Task<string?> Hold(IAmazonS3 s3, string bucket, string key, string versionId) =>
        (await s3.GetObjectLegalHoldAsync(new GetObjectLegalHoldRequest { BucketName = bucket, Key = key, VersionId = versionId })).LegalHold?.Status?.Value;

    private static Task PutHold(IAmazonS3 s3, string bucket, string key, string versionId, ObjectLockLegalHoldStatus status) =>
        s3.PutObjectLegalHoldAsync(new PutObjectLegalHoldRequest
        {
            BucketName = bucket,
            Key = key,
            VersionId = versionId,
            LegalHold = new ObjectLockLegalHold { Status = status },
        });

    private static async Task LiftHolds(IAmazonS3 s3, string bucket)
    {
        foreach (var v in (await S3Fidelity.AllVersions(s3, bucket)).Versions)
        {
            await PutHold(s3, bucket, v.Key, v.VersionId, ObjectLockLegalHoldStatus.Off);
        }
    }
}
