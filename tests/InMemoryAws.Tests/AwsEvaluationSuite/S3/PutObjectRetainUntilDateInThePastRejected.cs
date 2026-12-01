// Translated from behavioral/s3/check_put_object_retain_until_date_in_the_past_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-object-retain-until-date-in-the-past-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutObjectRetainUntilDateInThePastRejected
{
    private static readonly byte[] Body = "governance-retention-must-name-a-future-date"u8.ToArray();
    private static readonly (string Code, string Message) PastRetention = ("InvalidArgument", "The retain until date must be in the future!");

    /// <summary>
    /// PutObject with an ObjectLockRetainUntilDate in the past is refused on a lock-enabled
    /// bucket and stores nothing, and the same key under a future date is accepted and reads back
    /// with that mode and date.
    /// </summary>
    [Test]
    [DisplayName("s3.put-object-retain-until-date-in-the-past-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateObjectLockBucket(ctx, "sim2real-behav-lockpast-");

        const string key = "under-lock";
        var staleDate = FidelityTime.UtcNow.UtcDateTime - TimeSpan.FromDays(1);

        await ExpectError(
            () => s3.PutObjectAsync(new PutObjectRequest
            {
                BucketName = bucket,
                Key = key,
                InputStream = new MemoryStream(Body),
                ObjectLockMode = ObjectLockMode.Governance,
                ObjectLockRetainUntilDate = staleDate,
            }),
            PastRetention.Code,
            PastRetention.Message);

        var afterRefusal = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket });
        Ensure(
            (afterRefusal.KeyCount ?? 0) == 0,
            $"the refused PutObject left {Py.Repr(afterRefusal.KeyCount)} object(s) behind; a rejected call must create nothing");

        var soundDate = FidelityTime.UtcNow.UtcDateTime + TimeSpan.FromDays(1);
        await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = key,
            InputStream = new MemoryStream(Body),
            ObjectLockMode = ObjectLockMode.Governance,
            ObjectLockRetainUntilDate = soundDate,
        });

        var locked = await s3.GetObjectMetadataAsync(bucket, key);
        Ensure(
            locked.ObjectLockMode?.Value == "GOVERNANCE",
            $"the accepted object reports ObjectLockMode={Py.Repr(locked.ObjectLockMode?.Value)}, want 'GOVERNANCE'");
        var until = S3Fidelity.Utc(locked.ObjectLockRetainUntilDate);
        Ensure(
            Math.Abs((until - soundDate).TotalSeconds) < 1.0,
            $"the accepted object reports ObjectLockRetainUntilDate={Stamp(until)}, want {Stamp(soundDate)}");
    }

    /// <summary><c>expect_error(fn, code, message)</c>.</summary>
    private static async Task ExpectError(Func<Task> call, string code, string message)
    {
        var (gotCode, gotMessage) = await S3Fidelity.ClientError(call, "expected the call to be refused, but it succeeded");
        Ensure(gotCode == code, $"expected error code {Py.Repr(code)}, got {Py.Repr(gotCode)}: {Py.Repr(gotMessage)}");
        Ensure(gotMessage == message, $"expected message {Py.Repr(message)}, got {Py.Repr(gotMessage)}");
    }

    private static string Stamp(DateTime value) => value.ToString("yyyy-MM-dd'T'HH:mm:ss.ffffff'Z'", CultureInfo.InvariantCulture);
}
