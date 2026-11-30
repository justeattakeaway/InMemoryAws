// Translated from behavioral/s3/check_object_lock_default_retention_of_zero_days_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.object-lock-default-retention-of-zero-days-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ObjectLockDefaultRetentionOfZeroDaysRejected
{
    private static readonly (string, string) Expected = ("InvalidArgument", "Default retention period must be a positive integer value.");

    /// <summary>
    /// A default retention of zero days is refused and new uploads stay unlocked; one day is
    /// accepted and the next upload inherits a governance lock about a day long.
    /// </summary>
    [Test]
    [DisplayName("s3.object-lock-default-retention-of-zero-days-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.TaggedObjectLockBucket(ctx, "sim2real-lockzero-", "object-lock-default-retention-of-zero-days-rejected");

        var got = await S3Fidelity.Error(
            () => S3LockConfiguration.Put(s3, bucket, "GOVERNANCE", days: 0),
            "expected the configuration to be refused, but it was stored");
        Ensure((got.Code, got.Message) == Expected, $"a zero-day default retention gave {S3Fidelity.Repr((got.Code, got.Message))}, expected {S3Fidelity.Repr(Expected)}");

        var stored = await S3LockConfiguration.Read(ctx, bucket);
        Ensure(Py.Equal(stored, S3LockConfiguration.Dict()), $"after the refusal the bucket's lock configuration reads {Py.Repr(stored)}");
        var plain = await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "before.txt", ContentBody = "unlocked" });
        var head = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = "before.txt", VersionId = plain.VersionId });
        Ensure(string.IsNullOrEmpty(head.ObjectLockMode?.Value), $"an upload after the refused rule is locked with {Py.Repr(head.ObjectLockMode?.Value)}");

        await S3LockConfiguration.Put(s3, bucket, "GOVERNANCE", days: 1);
        stored = await S3LockConfiguration.Read(ctx, bucket);
        Ensure(Py.Equal(stored, S3LockConfiguration.Dict("GOVERNANCE", days: 1)), $"the one-day rule reads back as {Py.Repr(stored)}");

        var start = ctx.Time.GetUtcNow().UtcDateTime;
        var locked = await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "after.txt", ContentBody = "locked" });
        var end = ctx.Time.GetUtcNow().UtcDateTime;
        head = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = "after.txt", VersionId = locked.VersionId });
        Ensure(head.ObjectLockMode == ObjectLockMode.Governance, $"an upload under the one-day rule carries mode {Py.Repr(head.ObjectLockMode?.Value)}");
        var until = S3Fidelity.Utc(head.ObjectLockRetainUntilDate);
        var low = start.AddDays(1).AddMinutes(-5);
        var high = end.AddDays(1).AddMinutes(5);
        Ensure(low <= until && until <= high, $"retain-until {until:O} is not one day after the upload");
    }
}
