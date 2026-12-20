// Translated from behavioral/s3/check_object_lock_configuration_read_of_an_absent_bucket_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.object-lock-configuration-read-of-an-absent-bucket-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ObjectLockConfigurationReadOfAnAbsentBucketRejected
{
    private const string Check = "object-lock-configuration-read-of-an-absent-bucket-rejected";
    private static readonly (string? Code, string? Message) NoBucket = ("NoSuchBucket", "The specified bucket does not exist");
    private static readonly (string? Code, string? Message) NoLock = ("ObjectLockConfigurationNotFoundError", "Object Lock configuration does not exist for this bucket");

    /// <summary>
    /// Reading the Object Lock configuration of a bucket that does not exist, never created or
    /// deleted, is refused NoSuchBucket, unlike a live bucket with or without Object Lock.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/object-lock-managing.html
    /// </summary>
    [Test]
    [DisplayName("s3.object-lock-configuration-read-of-an-absent-bucket-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        Tag[] tags = [new Tag { Key = "sim2real", Value = Check }];
        var locked = await S3Fidelity.CreateBucket(ctx, "sim2real-olk-", objectLockEnabled: true, tags: tags);
        var plain = await S3Fidelity.CreateBucket(ctx, "sim2real-olp-", tags: tags);
        var never = FidelityContext.UniqueName("sim2real-oln-");

        // Positive control: the live lock-enabled bucket answers with its configuration.
        var conf = await S3LockConfiguration.Read(ctx, locked);
        Ensure(Py.Equal(conf, S3LockConfiguration.Dict()), $"a bucket created with Object Lock and no default rule read back {Py.Repr(conf)}");

        // A live bucket without Object Lock is refused differently: the bucket exists.
        var got = await Refusal(() => Read(s3, plain));
        Ensure(got == NoLock, $"the live bucket without Object Lock was refused {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(NoLock)}");
        got = await Refusal(() => Read(s3, never));
        Ensure(got == NoBucket, $"a never-created bucket name was refused {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(NoBucket)}");

        await s3.DeleteBucketAsync(locked);
        var deleted = await UntilRefusedAs(() => Read(s3, locked), NoBucket);
        Ensure(deleted == S3Fidelity.Repr(NoBucket), $"the deleted lock-enabled bucket's configuration read gave {deleted}, expected {S3Fidelity.Repr(NoBucket)}");
        got = await S3Fidelity.HeadErrorPair(() => s3.HeadBucketAsync(new HeadBucketRequest { BucketName = locked }));
        Ensure(got == ("404", "Not Found"), $"HeadBucket on the deleted bucket gave {S3Fidelity.Repr(got)}");

        // The never-created name stays unclaimed: the refusal created nothing.
        got = await S3Fidelity.HeadErrorPair(() => s3.HeadBucketAsync(new HeadBucketRequest { BucketName = never }));
        Ensure(got == ("404", "Not Found"), $"HeadBucket on the never-created name gave {S3Fidelity.Repr(got)}");
    }

    private static Task<GetObjectLockConfigurationResponse> Read(IAmazonS3 s3, string bucket) =>
        s3.GetObjectLockConfigurationAsync(new GetObjectLockConfigurationRequest { BucketName = bucket });

    private static Task<(string? Code, string? Message)> Refusal(Func<Task> call) =>
        S3Fidelity.ErrorPair(call, "the read was expected to be refused, but it answered");

    /// <summary>
    /// <c>_until_refused_as</c>: polls <paramref name="call"/> until it is refused with
    /// <paramref name="want"/>, and returns the repr of the last answer ("answered" for a success).
    /// </summary>
    private static async Task<string> UntilRefusedAs(Func<Task> call, (string? Code, string? Message) want, double budgetS = 60.0)
    {
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var error = await FidelityContext.CaptureError(call);
            var got = error is null ? "'answered'" : S3Fidelity.Repr((error.Code, error.Message));
            if (error is not null && (error.Code, error.Message) == want)
            {
                return got;
            }

            if (clock.Elapsed.TotalSeconds > budgetS)
            {
                return got;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
