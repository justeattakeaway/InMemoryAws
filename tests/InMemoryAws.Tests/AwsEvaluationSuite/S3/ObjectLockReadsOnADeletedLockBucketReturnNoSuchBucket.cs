// Translated from behavioral/s3/check_object_lock_reads_on_a_deleted_lock_bucket_return_no_such_bucket.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.object-lock-reads-on-a-deleted-lock-bucket-return-no-such-bucket</summary>
[Category("AwsEvaluationSuite")]
public sealed class ObjectLockReadsOnADeletedLockBucketReturnNoSuchBucket
{
    private static readonly (string? Code, string? Message) NoBucket = ("NoSuchBucket", "The specified bucket does not exist");

    /// <summary>
    /// Once a lock-enabled bucket is deleted, its lock configuration and a former object's legal
    /// hold read as NoSuchBucket rather than the stored state, and a new lock configuration is refused.
    /// </summary>
    [Test]
    [DisplayName("s3.object-lock-reads-on-a-deleted-lock-bucket-return-no-such-bucket")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-lkdel-", objectLockEnabled: true);
        const string key = "vault/statement.txt";

        // the object predates the default rule, so it carries no retention and stays deletable
        var version = (await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = key,
            InputStream = new MemoryStream("closing balance 1200\n"u8.ToArray()),
            ObjectLockLegalHoldStatus = ObjectLockLegalHoldStatus.Off,
        })).VersionId;
        var hold = (await s3.GetObjectLegalHoldAsync(new GetObjectLegalHoldRequest { BucketName = bucket, Key = key, VersionId = version })).LegalHold?.Status?.Value;
        Ensure(hold == "OFF", $"the stored version's legal hold read back as {Py.Repr(hold is null ? null : new Dictionary<string, object?> { ["Status"] = hold })}");
        await S3LockConfiguration.Put(s3, bucket, "GOVERNANCE", days: 1);
        var stored = await S3LockConfiguration.Read(ctx, bucket);
        Ensure(Py.Equal(stored, S3LockConfiguration.Dict("GOVERNANCE", days: 1)), $"the live bucket's lock configuration read back as {Py.Repr(stored)}");

        await s3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = key, VersionId = version });
        await s3.DeleteBucketAsync(bucket);
        var got = await LockConfigRefusal(ctx, s3, bucket);
        Ensure(got == NoBucket, $"the deleted bucket's lock configuration read answered {S3Fidelity.Repr(got)}");
        got = await Refused(() => s3.GetObjectLegalHoldAsync(new GetObjectLegalHoldRequest { BucketName = bucket, Key = key, VersionId = version }));
        Ensure(got == NoBucket, $"the former version's legal-hold read answered {S3Fidelity.Repr(got)}");
        got = await Refused(() => S3LockConfiguration.Put(s3, bucket, "GOVERNANCE", days: 1));
        Ensure(got == NoBucket, $"a lock configuration write to the deleted bucket answered {S3Fidelity.Repr(got)}");
        var head = await S3Fidelity.HeadErrorPair(() => s3.HeadBucketAsync(new HeadBucketRequest { BucketName = bucket }));
        Ensure(head.Code == "404", $"HeadBucket on the deleted bucket answered {S3Fidelity.Repr(head)}, expected 404");
    }

    private static Task<(string? Code, string? Message)> Refused(Func<Task> call) =>
        S3Fidelity.ErrorPair(call, "the call was expected to be refused, yet it returned");

    /// <summary><c>_lock_config_refusal</c>: polls GetObjectLockConfiguration until it is refused.</summary>
    private static async Task<(string? Code, string? Message)> LockConfigRefusal(FidelityContext ctx, IAmazonS3 s3, string bucket)
    {
        var budget = Math.Max(15.0, Math.Min(120.0, ctx.TimeLeftSeconds - 60));
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var error = await FidelityContext.CaptureError(() => s3.GetObjectLockConfigurationAsync(new GetObjectLockConfigurationRequest { BucketName = bucket }));
            if (error is not null)
            {
                return (error.Code, error.Message);
            }

            Ensure(clock.Elapsed.TotalSeconds <= budget, "the deleted bucket still served its lock configuration");
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
