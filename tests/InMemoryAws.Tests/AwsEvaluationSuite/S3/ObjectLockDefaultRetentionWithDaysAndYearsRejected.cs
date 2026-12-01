// Translated from behavioral/s3/check_object_lock_default_retention_with_days_and_years_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.object-lock-default-retention-with-days-and-years-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ObjectLockDefaultRetentionWithDaysAndYearsRejected
{
    private static readonly (string, string) Expected =
        ("MalformedXML", "The XML you provided was not well-formed or did not validate against our published schema");

    /// <summary>
    /// A default retention naming both Days and Years is refused and leaves uploads unlocked;
    /// Years alone is accepted and the next upload is locked for about that many years.
    /// </summary>
    [Test]
    [DisplayName("s3.object-lock-default-retention-with-days-and-years-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.TaggedObjectLockBucket(ctx, "sim2real-lockboth-", "object-lock-default-retention-with-days-and-years-rejected");

        var got = await S3Fidelity.Error(
            () => S3LockConfiguration.Put(s3, bucket, "GOVERNANCE", days: 1, years: 1),
            "the rule was accepted");
        Ensure((got.Code, got.Message) == Expected, $"Days with Years gave {S3Fidelity.Repr((got.Code, got.Message))}, expected {S3Fidelity.Repr(Expected)}");

        var config = await S3LockConfiguration.Read(ctx, bucket);
        Ensure(!config.ContainsKey("Rule"), $"the refused rule was stored: {Py.Repr(config)}");
        var first = await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "first.txt", ContentBody = "first" });
        var head = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = "first.txt", VersionId = first.VersionId });
        Ensure(head.ObjectLockRetainUntilDate is null, $"an upload after the refused rule is retained until {head.ObjectLockRetainUntilDate:O}");

        await S3LockConfiguration.Put(s3, bucket, "GOVERNANCE", years: 1);
        config = await S3LockConfiguration.Read(ctx, bucket);
        Ensure(Py.Equal(config, S3LockConfiguration.Dict("GOVERNANCE", years: 1)), $"the Years-only rule reads back as {Py.Repr(config)}");

        var start = ctx.Time.GetUtcNow().UtcDateTime;
        var second = await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "second.txt", ContentBody = "second" });
        head = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = "second.txt", VersionId = second.VersionId });
        Ensure(head.ObjectLockMode == ObjectLockMode.Governance, $"an upload under the Years rule carries mode {Py.Repr(head.ObjectLockMode?.Value)}");
        var until = S3Fidelity.Utc(head.ObjectLockRetainUntilDate);
        Ensure(
            start.AddDays(364) <= until && until <= start.AddDays(367),
            $"retain-until {until:O} is not about one year after the upload at {start:O}");
    }
}
