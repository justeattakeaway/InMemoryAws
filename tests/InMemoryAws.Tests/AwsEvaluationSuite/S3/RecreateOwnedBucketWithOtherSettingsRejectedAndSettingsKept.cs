// Translated from behavioral/s3/check_recreate_owned_bucket_with_other_settings_rejected_and_settings_kept.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.recreate-owned-bucket-with-other-settings-rejected-and-settings-kept</summary>
[Category("AwsEvaluationSuite")]
public sealed class RecreateOwnedBucketWithOtherSettingsRejectedAndSettingsKept
{
    private const string Check = "recreate-owned-bucket-with-other-settings-rejected-and-settings-kept";
    private const string Owned = "Your previous request to create the named bucket succeeded and you already own it.";
    private const string NoLock = "Object Lock configuration does not exist for this bucket";

    /// <summary>
    /// Outside us-east-1, re-creating a bucket this account owns while asking for ObjectWriter
    /// ownership and Object Lock is BucketAlreadyOwnedByYou and leaves the bucket's ownership, lock
    /// and versioning state as they were.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_CreateBucket.html
    /// </summary>
    [Test]
    [DisplayName("s3.recreate-owned-bucket-with-other-settings-rejected-and-settings-kept")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = FidelityContext.UniqueName("sim2real-recr-");
        await s3.PutBucketAsync(S3Fidelity.CreateBucketRequest(ctx, bucket));
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, bucket));
        await S3Fidelity.TagBucket(s3, bucket, Check);
        var control = FidelityContext.UniqueName("sim2real-recr-");
        await s3.PutBucketAsync(WithSettings(S3Fidelity.CreateBucketRequest(ctx, control)));
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, control));
        await S3Fidelity.TagBucket(s3, control, Check);

        var controlOwnership = await Ownership(s3, control);
        Ensure(controlOwnership == "ObjectWriter", $"a new bucket created with ObjectWriter must read it back, got {Py.Repr(controlOwnership)}");
        var lockState = await LockState(s3, control);
        Ensure(lockState == ("configured", "Enabled"), $"a new bucket created with Object Lock must have it enabled, got {S3Fidelity.Repr(lockState)}");
        var controlVersioning = await S3Fidelity.VersioningStatus(s3, control);
        Ensure(controlVersioning == "Enabled", $"a new bucket created with Object Lock must have versioning enabled, got {Py.Repr(controlVersioning)}");

        var before = await Ownership(s3, bucket);
        Ensure(before == "BucketOwnerEnforced", $"a bucket created without ownership settings must be BucketOwnerEnforced, got {Py.Repr(before)}");
        lockState = await LockState(s3, bucket);
        Ensure(lockState == ("ObjectLockConfigurationNotFoundError", NoLock), $"a bucket created without Object Lock must have none, got {S3Fidelity.Repr(lockState)}");

        var refused = await S3Fidelity.ErrorPair(
            () => s3.PutBucketAsync(WithSettings(S3Fidelity.CreateBucketRequest(ctx, bucket))),
            "expected a refusal, but the call succeeded");
        Ensure(refused == ("BucketAlreadyOwnedByYou", Owned), $"re-creating an owned bucket must be BucketAlreadyOwnedByYou, got {S3Fidelity.Repr(refused)}");
        var after = await Ownership(s3, bucket);
        Ensure(after == "BucketOwnerEnforced", $"the re-create must not apply its ObjectWriter ownership, bucket reads {Py.Repr(after)}");
        lockState = await LockState(s3, bucket);
        Ensure(lockState == ("ObjectLockConfigurationNotFoundError", NoLock), $"the re-create must not enable Object Lock, got {S3Fidelity.Repr(lockState)}");
        var versioning = await S3Fidelity.VersioningStatus(s3, bucket);
        Ensure(versioning is null, $"the re-create must not enable versioning as Object Lock would, got {Py.Repr(versioning)}");
    }

    /// <summary><c>_create_args(ctx, bucket, ObjectOwnership="ObjectWriter", ObjectLockEnabledForBucket=True)</c>.</summary>
    private static PutBucketRequest WithSettings(PutBucketRequest request)
    {
        request.ObjectOwnership = ObjectOwnership.ObjectWriter;
        request.ObjectLockEnabledForBucket = true;
        return request;
    }

    private static async Task<string?> Ownership(IAmazonS3 s3, string bucket) => (await S3Fidelity.OwnershipRules(s3, bucket))[0];

    /// <summary><c>_lock_state</c>: (Code, Message) GetObjectLockConfiguration answers, or ("configured", ObjectLockEnabled).</summary>
    private static async Task<(string? Code, string? Message)> LockState(IAmazonS3 s3, string bucket)
    {
        var (response, error) = await FidelityContext.Capture(() => s3.GetObjectLockConfigurationAsync(new GetObjectLockConfigurationRequest { BucketName = bucket }));
        return error is null ? ("configured", response!.ObjectLockConfiguration?.ObjectLockEnabled?.Value) : (error.Code, error.Message);
    }
}
