// Translated from behavioral/s3/check_lifecycle_transition_without_storage_class_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.lifecycle-transition-without-storage-class-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class LifecycleTransitionWithoutStorageClassRejected
{
    private const string Check = "lifecycle-transition-without-storage-class-rejected";

    /// <summary>
    /// A Transition or NoncurrentVersionTransition with no StorageClass is refused and changes no stored
    /// rule, while a rule with no transition needs no StorageClass at all.
    /// </summary>
    [Test]
    [DisplayName("s3.lifecycle-transition-without-storage-class-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-lcclass-");

        var expiryOnly = Rule("expire-only");
        expiryOnly.Expiration = new LifecycleRuleExpiration { Days = 400 };
        await S3Fidelity.PutLifecycle(s3, bucket, expiryOnly);
        await Stored(ctx, s3, bucket, expiryOnly);

        var noClass = Rule("no-class");
        noClass.Transitions = [new LifecycleTransition { Days = 30 }];
        var got = await Refused(() => S3Fidelity.PutLifecycle(s3, bucket, noClass));
        Ensure(got == S3Fidelity.SchemaRefusal, $"a Transition with Days and no StorageClass gave {S3Fidelity.Repr(got)}");
        await Stored(ctx, s3, bucket, expiryOnly);

        var noClassNoncurrent = Rule("no-class-noncurrent");
        noClassNoncurrent.NoncurrentVersionTransitions = [new LifecycleRuleNoncurrentVersionTransition { NoncurrentDays = 30 }];
        got = await Refused(() => S3Fidelity.PutLifecycle(s3, bucket, noClassNoncurrent));
        Ensure(got == S3Fidelity.SchemaRefusal, $"a NoncurrentVersionTransition with NoncurrentDays and no StorageClass gave {S3Fidelity.Repr(got)}");
        await Stored(ctx, s3, bucket, expiryOnly);

        var classed = Rule("with-class");
        classed.Transitions = [new LifecycleTransition { Days = 30, StorageClass = S3StorageClass.StandardInfrequentAccess }];
        classed.NoncurrentVersionTransitions = [new LifecycleRuleNoncurrentVersionTransition { NoncurrentDays = 30, StorageClass = S3StorageClass.StandardInfrequentAccess }];
        await S3Fidelity.PutLifecycle(s3, bucket, classed);
        await Stored(ctx, s3, bucket, classed);
    }

    private static LifecycleRule Rule(string ruleId) => new() { Id = ruleId, Status = LifecycleRuleStatus.Enabled, Filter = new LifecycleFilter { Prefix = "cold/" } };

    private static Task<(string? Code, string? Message)> Refused(Func<Task> call) => S3Fidelity.ErrorPair(call, "expected a refusal, the put was accepted");

    /// <summary><c>_stored</c>: reads the lifecycle rules until they equal <paramref name="expected"/>, within a bounded window.</summary>
    private static async Task Stored(FidelityContext ctx, IAmazonS3 s3, string bucket, LifecycleRule expected)
    {
        var want = S3Fidelity.BotoRules(expected);
        var stop = Math.Max(15.0, Math.Min(90.0, ctx.TimeLeftSeconds - 30));
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var got = await S3Fidelity.LifecycleRulesOrCode(s3, bucket);
            if (Py.Equal(got, want))
            {
                return;
            }

            if (clock.Elapsed.TotalSeconds > stop)
            {
                throw Fail($"stored lifecycle rules stayed {Py.Repr(got)}, expected {Py.Repr(want)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
