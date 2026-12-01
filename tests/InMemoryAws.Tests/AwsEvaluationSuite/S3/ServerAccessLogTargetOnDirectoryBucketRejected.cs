// Translated from behavioral/s3/check_server_access_log_target_on_directory_bucket_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.server-access-log-target-on-directory-bucket-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ServerAccessLogTargetOnDirectoryBucketRejected
{
    private const string Check = "server-access-log-target-on-directory-bucket-rejected";

    private const string NoTarget = "The target bucket for logging does not exist";

    /// <summary>
    /// PutBucketLogging naming a directory bucket as the log destination is refused and leaves the
    /// source bucket's logging off; the same call naming a general purpose bucket takes effect.
    /// </summary>
    [Test]
    [DisplayName("s3.server-access-log-target-on-directory-bucket-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;

        var source = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-alt-src-");
        var goodTarget = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-alt-dst-");
        var dirTarget = await DirectoryBucketLoggingCallsRejected.DirectoryBucket(ctx, "sim2real-alt-", Check);

        var before = (await s3.GetBucketLoggingAsync(new GetBucketLoggingRequest { BucketName = source })).BucketLoggingConfig;
        Ensure(before?.TargetBucketName is null, $"a new bucket already had logging: {Py.Repr(before?.TargetBucketName)}");

        var got = await S3Fidelity.ErrorPair(
            () => s3.PutBucketLoggingAsync(new PutBucketLoggingRequest
            {
                BucketName = source,
                LoggingConfig = new S3BucketLoggingConfig { TargetBucketName = dirTarget, TargetPrefix = "logs/" },
            }),
            "expected a refusal, the request succeeded");
        Ensure(got == ("InvalidTargetBucketForLogging", NoTarget), $"a directory bucket as the log destination gave {S3Fidelity.Repr(got)}");
        var after = (await s3.GetBucketLoggingAsync(new GetBucketLoggingRequest { BucketName = source })).BucketLoggingConfig;
        Ensure(after?.TargetBucketName is null, $"the refused call still enabled logging: {Py.Repr(after?.TargetBucketName)}");

        // Legal neighbour: the identical request with a general purpose destination.
        await s3.PutBucketLoggingAsync(new PutBucketLoggingRequest
        {
            BucketName = source,
            LoggingConfig = new S3BucketLoggingConfig { TargetBucketName = goodTarget, TargetPrefix = "logs/" },
        });
        var enabled = (await s3.GetBucketLoggingAsync(new GetBucketLoggingRequest { BucketName = source })).BucketLoggingConfig;
        Ensure(
            (enabled?.TargetBucketName, enabled?.TargetPrefix) == (goodTarget, "logs/"),
            $"logging to a general purpose bucket read back as {Py.Repr(enabled?.TargetBucketName)}, {Py.Repr(enabled?.TargetPrefix)}");
    }
}
