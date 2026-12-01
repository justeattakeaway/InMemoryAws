// Translated from behavioral/s3/check_s3_lcp_transition_date_off_midnight_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lcp-transition-date-off-midnight-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3LcpTransitionDateOffMidnightRejected
{
    /// <summary>
    /// A Transition Date that is not midnight UTC is refused InvalidArgument, and the bucket's existing
    /// lifecycle configuration survives the refused write unchanged.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lcp-transition-date-off-midnight-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3LcpFidelity.MakeBucket(ctx);

        // Positive control: a valid configuration lands and settles, so the refusal below is about the
        // one broken field and not about the bucket or the API.
        var before = await S3LcpFidelity.PutControl(s3, bucket, [S3LcpFidelity.KeepControl()]);

        // The ONE thing broken: a TRANSITION, not an expiration, dated off midnight.
        var got = await S3LcpFidelity.Error(() => S3Fidelity.PutLifecycle(s3, bucket, new LifecycleRule
        {
            Id = "dated",
            Status = LifecycleRuleStatus.Enabled,
            Filter = new LifecycleFilter(),
            Transitions = [new LifecycleTransition { StorageClass = S3StorageClass.Glacier, Date = new DateTime(2031, 1, 1, 5, 0, 0, DateTimeKind.Utc) }],
        }));
        Ensure(
            got == ("InvalidArgument", "'Date' must be at midnight GMT"),
            "Transition.Date must be at midnight GMT (05:00 was sent): "
            + $"expected (InvalidArgument, \"'Date' must be at midnight GMT\"), got {S3Fidelity.Repr(got)}");

        // Effect absent: the refused write replaced nothing.
        await S3LcpFidelity.AssertUnchanged(s3, bucket, before);
    }
}
