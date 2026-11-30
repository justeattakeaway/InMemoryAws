// Translated from behavioral/s3/check_object_lock_configuration_without_rule_clears_default_retention.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.object-lock-configuration-without-rule-clears-default-retention</summary>
[Category("AwsEvaluationSuite")]
public sealed class ObjectLockConfigurationWithoutRuleClearsDefaultRetention
{
    /// <summary>
    /// A lock configuration that names ObjectLockEnabled without a Rule removes the bucket's
    /// default retention: the read-back carries no Rule and a new object gets no retention.
    /// </summary>
    [Test]
    [DisplayName("s3.object-lock-configuration-without-rule-clears-default-retention")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.TaggedObjectLockBucket(ctx, "sim2real-olclear-", "object-lock-clear-default");

        await S3LockConfiguration.Put(s3, bucket, "GOVERNANCE", days: 1);
        var withRule = await S3LockConfiguration.Read(ctx, bucket);
        Ensure(
            Py.Equal(withRule, S3LockConfiguration.Dict("GOVERNANCE", days: 1)),
            $"the configuration with a default rule must read back as written; got {Py.Repr(withRule)}");

        await S3LockConfiguration.Put(s3, bucket);
        var cleared = await S3LockConfiguration.Read(ctx, bucket);
        Ensure(
            Py.Equal(cleared, S3LockConfiguration.Dict()),
            $"a configuration written without a Rule must read back with Object Lock enabled and no default rule; got {Py.Repr(cleared)}");

        var versioning = await S3Fidelity.VersioningStatus(s3, bucket);
        Ensure(versioning == "Enabled", $"clearing the default rule must leave versioning Enabled; got {Py.Repr(versioning)}");

        const string key = "written-after-clear.txt";
        var put = await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "no default retention applies" });
        var head = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = key, VersionId = put.VersionId });
        var lockFields = new Dictionary<string, object?>();
        if (head.ObjectLockMode is not null && !string.IsNullOrEmpty(head.ObjectLockMode.Value))
        {
            lockFields["ObjectLockMode"] = head.ObjectLockMode.Value;
        }

        if (head.ObjectLockRetainUntilDate is not null)
        {
            lockFields["ObjectLockRetainUntilDate"] = head.ObjectLockRetainUntilDate.Value.ToString("O");
        }

        Ensure(lockFields.Count == 0, $"an object written after the rule was removed must carry no retention; got {Py.Repr(lockFields)}");

        var got = await S3Fidelity.Error(
            () => s3.GetObjectRetentionAsync(new GetObjectRetentionRequest { BucketName = bucket, Key = key, VersionId = put.VersionId }),
            "expected a refusal, but the call returned a retention");
        var want = ("NoSuchObjectLockConfiguration", "The specified object does not have a ObjectLock configuration");
        Ensure((got.Code, got.Message) == want, $"GetObjectRetention on the unretained version must answer {S3Fidelity.Repr(want)}; got {S3Fidelity.Repr((got.Code, got.Message))}");

        using var body = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key, VersionId = put.VersionId });
        var bytes = await S3Fidelity.ReadBody(body);
        Ensure(bytes.SequenceEqual("no default retention applies"u8.ToArray()), $"stored body read back as {Py.Repr(bytes)}");
    }
}
