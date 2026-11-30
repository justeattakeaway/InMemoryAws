// Translated from behavioral/s3/check_directory_bucket_logging_calls_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-logging-calls-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketLoggingCallsRejected
{
    private const string Check = "directory-bucket-logging-calls-rejected";

    private const string NotAllowed = "The specified method is not allowed against this resource.";

    private const string NotImplemented = "The information you provided implies functionality that is not implemented.";

    /// <summary>
    /// A directory bucket refuses GetBucketLogging and PutBucketLogging, since server access
    /// logs exist only for general purpose buckets; a general purpose bucket takes the same calls.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-logging-calls-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var ctl = ctx.S3Control;

        var target = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-dlg-t-");
        var source = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-dlg-s-");
        var directory = await DirectoryBucket(ctx);

        // Positive control: logging configured on a general purpose bucket reads back.
        await s3.PutBucketLoggingAsync(new PutBucketLoggingRequest
        {
            BucketName = source,
            LoggingConfig = new S3BucketLoggingConfig { TargetBucketName = target, TargetPrefix = "gp/" },
        });
        var read = (await s3.GetBucketLoggingAsync(new GetBucketLoggingRequest { BucketName = source })).BucketLoggingConfig;
        Ensure(
            (read?.TargetBucketName, read?.TargetPrefix) == (target, "gp/"),
            $"the general purpose bucket's logging read back as {Py.Repr(read?.TargetBucketName)}, {Py.Repr(read?.TargetPrefix)}");

        var (readCode, readMessage) = await S3Fidelity.ErrorPair(
            () => ctl.GetBucketLoggingAsync(new GetBucketLoggingRequest { BucketName = directory }),
            "the call was accepted where a refusal was expected");
        Ensure(readCode == "MethodNotAllowed", $"GetBucketLogging gave code {Py.Repr(readCode)}");
        Ensure(readMessage == NotAllowed, $"GetBucketLogging gave message {Py.Repr(readMessage)}");

        var (writeCode, writeMessage) = await S3Fidelity.ErrorPair(
            () => ctl.PutBucketLoggingAsync(new PutBucketLoggingRequest
            {
                BucketName = directory,
                LoggingConfig = new S3BucketLoggingConfig { TargetBucketName = target, TargetPrefix = "dir/" },
            }),
            "the call was accepted where a refusal was expected");
        Ensure(writeCode == "NotImplemented", $"PutBucketLogging gave code {Py.Repr(writeCode)}");
        Ensure(writeMessage == NotImplemented, $"PutBucketLogging gave message {Py.Repr(writeMessage)}");
    }

    /// <summary><c>_directory_bucket</c>: the first zone of the Region that takes one, tagged with the check.</summary>
    internal static async Task<string> DirectoryBucket(FidelityContext ctx, string prefix = "sim2real-dlg-", string check = Check)
    {
        var stem = FidelityContext.UniqueName(prefix);
        AwsError? last = null;
        foreach (var zone in S3Fidelity.ExpressZoneIds[ctx.Region])
        {
            var name = $"{stem}--{zone}--x-s3";
            last = await FidelityContext.CaptureError(() => S3Fidelity.CreateDirectoryBucketRaw(
                ctx.S3Control, name, S3Fidelity.DirectoryConfiguration(zone, tags: [new Tag { Key = "sim2real", Value = check }])));
            if (last is null)
            {
                ctx.OnCleanup(S3Fidelity.DeleteBucketTeardown(ctx.S3Control, name));
                return name;
            }
        }

        throw Fail($"no zone accepted a directory bucket: {last}");
    }
}
