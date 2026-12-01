// Translated from behavioral/s3/check_object_lock_on_suspended_versioning_bucket_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.object-lock-on-suspended-versioning-bucket-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ObjectLockOnSuspendedVersioningBucketRejected
{
    private const string NeedsEnabled = "Versioning must be 'Enabled' on the bucket to apply a Object Lock configuration";
    private const string NoLock = "Object Lock configuration does not exist for this bucket";
    private const string LockPinsVersioning = "An Object Lock configuration is present on this bucket, so the versioning state cannot be changed.";

    /// <summary>
    /// A bucket whose versioning was enabled and then suspended refuses Object Lock until versioning
    /// is Enabled again; once Object Lock is on, the bucket refuses to suspend versioning.
    /// </summary>
    [Test]
    [DisplayName("s3.object-lock-on-suspended-versioning-bucket-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-olsusp-");
        await S3Fidelity.TagBucket(s3, bucket, "object-lock-on-suspended-versioning-bucket-rejected");

        await S3Fidelity.PutVersioning(s3, bucket, "Enabled");
        await S3Fidelity.PutVersioning(s3, bucket, "Suspended");
        var status = await S3Fidelity.VersioningStatus(s3, bucket);
        Ensure(status == "Suspended", $"versioning should read Suspended before the lock, got {Py.Repr(status)}");

        var got = await Refusal(() => S3LockConfiguration.Put(s3, bucket));
        Ensure(got == ("InvalidBucketState", NeedsEnabled), $"Object Lock on a Suspended-versioning bucket was answered {S3Fidelity.Repr(got)}");
        var absent = await Refusal(() => s3.GetObjectLockConfigurationAsync(new GetObjectLockConfigurationRequest { BucketName = bucket }));
        Ensure(absent == ("ObjectLockConfigurationNotFoundError", NoLock), $"the refused lock left a readable configuration: {S3Fidelity.Repr(absent)}");

        await S3Fidelity.PutVersioning(s3, bucket, "Enabled");
        await S3LockConfiguration.Put(s3, bucket);
        var lockConfig = await S3LockConfiguration.Read(ctx, bucket);
        Ensure(
            lockConfig.GetValueOrDefault("ObjectLockEnabled") as string == "Enabled",
            $"after re-enabling versioning the lock should apply, read back {Py.Repr(lockConfig)}");

        var suspend = await Refusal(() => S3Fidelity.PutVersioning(s3, bucket, "Suspended"));
        Ensure(suspend == ("InvalidBucketState", LockPinsVersioning), $"suspending versioning under Object Lock was answered {S3Fidelity.Repr(suspend)}");
        var after = await S3Fidelity.VersioningStatus(s3, bucket);
        Ensure(after == "Enabled", $"the refused suspend changed versioning to {Py.Repr(after)}");
    }

    private static async Task<(string? Code, string? Message)> Refusal(Func<Task> call)
    {
        var error = await S3Fidelity.Error(call, "the call was expected to be refused but succeeded");
        return (error.Code, error.Message);
    }
}
