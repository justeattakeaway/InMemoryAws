// Translated from behavioral/s3/check_s3_lcp_short_transition_days_accepted_and_round_trip.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lcp-short-transition-days-accepted-and-round-trip</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3LcpShortTransitionDaysAcceptedAndRoundTrip
{
    /// <summary>
    /// PutBucketLifecycleConfiguration accepts transitions to STANDARD_IA after 1 day, ONEZONE_IA after
    /// 5 and GLACIER after 0, and GetBucketLifecycleConfiguration returns them exactly: S3 enforces no
    /// 30-day floor for these classes.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lcp-short-transition-days-accepted-and-round-trip")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3LcpFidelity.MakeBucket(ctx);
        LifecycleRule[] rules =
        [
            S3Fidelity.TransitionRule("ia-1", "ia/", [(1, "STANDARD_IA")]),
            S3Fidelity.TransitionRule("onezone-5", "oz/", [(5, "ONEZONE_IA")]),
            S3Fidelity.TransitionRule("glacier-0", "gl/", [(0, "GLACIER")]),
        ];
        await S3Fidelity.PutLifecycle(s3, bucket, rules);
        var read = await S3LcpFidelity.SettledLifecycle(
            s3, bucket, r => S3LcpFidelity.RuleIds(r).SequenceEqual(["ia-1", "onezone-5", "glacier-0"]), $"the short-transition configuration on {bucket}");
        List<object?> got = [.. S3LcpFidelity.Rules(read).Select(r => r["Transitions"])];
        List<object?> want = [.. rules.Select(r => S3Fidelity.Boto(r)["Transitions"])];
        Ensure(Py.Equal(got, want), $"the transitions read back as {Py.Repr(got)}, declared {Py.Repr(want)}");
    }
}
