// Translated from behavioral/s3__sqs/check_s3_notification_to_aws_managed_key_queue_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3Sqs;

/// <summary>s3__sqs.s3-notification-to-aws-managed-key-queue-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3NotificationToAwsManagedKeyQueueRejected
{
    private const string Check = "s3-notification-to-aws-managed-key-queue-rejected";
    private static readonly (string? Code, string? Message) X = ("InvalidArgument", "Unable to validate the following destination configurations");

    /// <summary>
    /// PutBucketNotificationConfiguration naming a queue encrypted with the AWS managed key
    /// alias/aws/sqs fails destination validation with InvalidArgument and leaves no configuration; a
    /// plain queue with the same policy validates.
    /// </summary>
    [Test]
    [DisplayName("s3__sqs.s3-notification-to-aws-managed-key-queue-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var s3 = ctx.S3;
        var bucket = FidelityContext.UniqueName("sim2real-mk-");
        await S3NotificationRuleChecks.CreateNamedBucket(ctx, bucket, check: null);
        var managed = await S3NotificationRuleChecks.CheckQueue(ctx, "sim2real-mk-aws-", Check, new() { ["KmsMasterKeyId"] = "alias/aws/sqs" });
        var plain = await S3NotificationRuleChecks.CheckQueue(ctx, "sim2real-mk-plain-", Check);
        foreach (var (url, arn) in new[] { managed, plain })
        {
            await S3NotificationRuleChecks.AllowService(sqs, url, arn, "s3.amazonaws.com", $"arn:aws:s3:::{bucket}");
        }

        static QueueConfiguration[] Config((string Url, string Arn) q) => [new QueueConfiguration { Queue = q.Arn, Events = ["s3:ObjectCreated:*"] }];

        var got = await S3Fidelity.ErrorPair(
            () => S3Fidelity.PutQueueRules(s3, bucket, Config(managed)),
            $"expected the call to be rejected with {S3Fidelity.Repr(X)}, but it SUCCEEDED");
        Ensure(got == X, $"expected {S3Fidelity.Repr(X)}, got {S3Fidelity.Repr(got)}");
        var left = await S3Fidelity.StoredQueueRules(s3, bucket);
        Ensure(left.Count == 0, $"the refused configuration was stored: {Py.Repr(left.Select(c => c.Queue).ToList())}");

        await S3Fidelity.PutQueueRules(s3, bucket, Config(plain));
        var stored = await S3Fidelity.StoredQueueRules(s3, bucket);
        Ensure(
            stored.Select(c => c.Queue).SequenceEqual([plain.Arn]),
            $"the control configuration reads {Py.Repr(stored.Select(c => c.Queue).ToList())}");
    }
}
