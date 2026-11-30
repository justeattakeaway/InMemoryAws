// Translated from behavioral/s3/check_put_bucket_logging_accepts_requester_pays_destination.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3Fidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-bucket-logging-accepts-requester-pays-destination</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutBucketLoggingAcceptsRequesterPaysDestination
{
    /// <summary>
    /// Requester Pays on a destination is not validated when logging is configured: the
    /// configuration is stored and read back, and the destination's payment setting is untouched.
    ///
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/ServerLogs.html
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/RequesterPaysBuckets.html
    /// </summary>
    [Test]
    [DisplayName("s3.put-bucket-logging-accepts-requester-pays-destination")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var source = FidelityContext.UniqueName("sim2real-logsrc-");
        var target = FidelityContext.UniqueName("sim2real-logrp-");

        await CreateNamedBucket(ctx, target);
        ctx.OnCleanup(() => EmptyAndDelete(s3, target));
        await AllowLogDelivery(ctx, target, source, "*", "ServerAccessLogsDelivery");
        await CreateNamedBucket(ctx, source);
        ctx.OnCleanup(() => EmptyAndDelete(s3, source));
        ctx.OnCleanup(async () =>
        {
            try
            {
                await PutLogging(s3, source, null);
            }
            catch (Amazon.S3.AmazonS3Exception ex) when (ex.ErrorCode == "NoSuchBucket")
            {
            }
        });

        var before = await LoggingEnabled(ctx, source);
        Ensure(before is null, $"a new bucket already reported logging: {Py.Repr(before)}");

        await s3.PutBucketRequestPaymentAsync(new PutBucketRequestPaymentRequest
        {
            BucketName = target,
            RequestPaymentConfiguration = new RequestPaymentConfiguration { Payer = "Requester" },
        });
        var payer = await Payer(s3, target);
        Ensure(payer == "Requester", $"Requester Pays did not take on the destination: {Py.Repr(payer)}");

        const string prefix = "access/";
        await PutLogging(s3, source, Dict(("TargetBucket", target), ("TargetPrefix", prefix)));

        var enabled = await LoggingEnabled(ctx, source);
        Ensure(enabled is not null, "logging into a Requester Pays destination did not read back");
        var got = (enabled.GetValueOrDefault("TargetBucket") as string, enabled.GetValueOrDefault("TargetPrefix") as string);
        Ensure(got == (target, prefix), $"logging read back (bucket, prefix) {Repr(got)}, expected the destination and {Py.Repr(prefix)}");

        payer = await Payer(s3, target);
        Ensure(payer == "Requester", $"configuring logging changed the destination's payment setting to {Py.Repr(payer)}");

        var targetLogging = await LoggingEnabled(ctx, target);
        Ensure(targetLogging is null, $"the destination itself gained a logging configuration: {Py.Repr(targetLogging)}");

        await PutLogging(s3, source, null);
        var after = await LoggingEnabled(ctx, source);
        Ensure(after is null, $"an empty BucketLoggingStatus left logging on: {Py.Repr(after)}");
    }

    private static async Task<string?> Payer(Amazon.S3.IAmazonS3 s3, string bucket) =>
        (await s3.GetBucketRequestPaymentAsync(new GetBucketRequestPaymentRequest { BucketName = bucket })).Payer;
}
