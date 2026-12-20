// Translated from behavioral/s3/check_copy_of_a_retained_object_has_no_retention_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.copy-of-a-retained-object-has-no-retention-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CopyOfARetainedObjectHasNoRetentionRejected
{
    private const string Check = "copy-of-a-retained-object-has-no-retention-rejected";

    private static readonly (string? Code, string? Message) NoRetention =
        ("NoSuchObjectLockConfiguration", "The specified object does not have a ObjectLock configuration");

    private static string Repr(ObjectLockRetention r) =>
        $"{{'Mode': {Py.Repr(r.Mode?.Value)}, 'RetainUntilDate': {Py.Repr(r.RetainUntilDate?.ToUniversalTime().ToString("O"))}}}";

    private static (string? Mode, DateTime? Until) Pair(ObjectLockRetention r) => (r.Mode?.Value, r.RetainUntilDate?.ToUniversalTime());

    /// <summary>
    /// CopyObject without lock headers, in a bucket with no default retention, makes a copy whose
    /// GetObjectRetention is NoSuchObjectLockConfiguration while the GOVERNANCE source keeps its own.
    /// </summary>
    [Test]
    [DisplayName("s3.copy-of-a-retained-object-has-no-retention-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-lockcopy-", objectLockEnabled: true);
        await S3Fidelity.TagBucket(s3, bucket, Check);

        var lockConfig = (await s3.GetObjectLockConfigurationAsync(new GetObjectLockConfigurationRequest { BucketName = bucket })).ObjectLockConfiguration;
        Ensure(
            lockConfig.ObjectLockEnabled?.Value == "Enabled" && lockConfig.Rule is null,
            $"the bucket's object lock configuration read back {{'ObjectLockEnabled': {Py.Repr(lockConfig.ObjectLockEnabled?.Value)}, 'Rule': {(lockConfig.Rule is null ? "None" : "...")}}}, expected enabled with no default rule");

        var now = FidelityTime.UtcNow.UtcDateTime + TimeSpan.FromDays(1);
        var until = new DateTime(now.Ticks - (now.Ticks % TimeSpan.TicksPerSecond), DateTimeKind.Utc);
        await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = "contract.pdf",
            ContentBody = "signed contract",
            ObjectLockMode = ObjectLockMode.Governance,
            ObjectLockRetainUntilDate = until,
        });
        var source = (await s3.GetObjectRetentionAsync(new GetObjectRetentionRequest { BucketName = bucket, Key = "contract.pdf" })).Retention;
        Ensure(Pair(source) == ("GOVERNANCE", until), $"the source's retention read back {Repr(source)}, expected GOVERNANCE until {until:O}");

        await s3.CopyObjectAsync(new CopyObjectRequest { SourceBucket = bucket, SourceKey = "contract.pdf", DestinationBucket = bucket, DestinationKey = "contract-copy.pdf" });
        var got = await S3Fidelity.ErrorPair(
            () => s3.GetObjectRetentionAsync(new GetObjectRetentionRequest { BucketName = bucket, Key = "contract-copy.pdf" }),
            "expected the call to be refused, but it answered");
        Ensure(got == NoRetention, $"GetObjectRetention on the copy answered {S3Fidelity.Repr(got)}, want {S3Fidelity.Repr(NoRetention)}");
        var head = await s3.GetObjectMetadataAsync(bucket, "contract-copy.pdf");
        Ensure(
            head.ObjectLockMode is null && head.ObjectLockRetainUntilDate is null,
            $"HeadObject on the copy reports lock fields ({Py.Repr(head.ObjectLockMode?.Value)}, {Py.Repr(head.ObjectLockRetainUntilDate?.ToString("O"))})");
        var copyBody = await S3Fidelity.GetBytes(s3, bucket, "contract-copy.pdf");
        Ensure(copyBody.SequenceEqual("signed contract"u8.ToArray()), $"the copy holds {Py.Repr(copyBody)}");
        var still = (await s3.GetObjectRetentionAsync(new GetObjectRetentionRequest { BucketName = bucket, Key = "contract.pdf" })).Retention;
        Ensure(Pair(still) == Pair(source), $"copying changed the source's retention to {Repr(still)}");

        await s3.PutObjectRetentionAsync(new PutObjectRetentionRequest
        {
            BucketName = bucket,
            Key = "contract-copy.pdf",
            Retention = new ObjectLockRetention { Mode = ObjectLockRetentionMode.Governance, RetainUntilDate = until },
        });
        var applied = (await s3.GetObjectRetentionAsync(new GetObjectRetentionRequest { BucketName = bucket, Key = "contract-copy.pdf" })).Retention;
        Ensure(Pair(applied) == ("GOVERNANCE", until), $"after PutObjectRetention the copy's retention read {Repr(applied)}");
    }
}
