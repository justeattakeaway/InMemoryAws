// Translated from behavioral/s3/check_s3_lcp_rule_without_an_action_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lcp-rule-without-an-action-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3LcpRuleWithoutAnActionRejected
{
    /// <summary>The exact refusal S3 answers with, independent of which filter spelling the rule used.</summary>
    private const string Message = "At least one action needs to be specified in a rule";

    /// <summary>
    /// A legacy top-level-Prefix rule with no action gets the same InvalidRequest and message as a
    /// Filter-scoped one, and the bucket's existing configuration survives the refused write.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lcp-rule-without-an-action-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3LcpFidelity.MakeBucket(ctx);

#pragma warning disable CS0618 // The legacy rule-level Prefix is the point of the check.
        // The control: a legacy top-level Prefix (no Filter), valid.
        var control = new LifecycleRule { Id = "control", Status = LifecycleRuleStatus.Enabled, Prefix = "keep/", Expiration = new LifecycleRuleExpiration { Days = 30 } };

        // The ONE thing broken relative to the control: no action at all.
        var bad = new LifecycleRule { Id = "idle", Status = LifecycleRuleStatus.Enabled, Prefix = "idle/" };
#pragma warning restore CS0618

        // Positive control: a valid configuration lands and settles, so the refusal below is about the
        // one broken field and not about the bucket or the API.
        var before = await S3LcpFidelity.PutControl(s3, bucket, [control]);

        var got = await S3LcpFidelity.Error(() => S3Fidelity.PutLifecycle(s3, bucket, bad));
        Ensure(
            got == ("InvalidRequest", Message),
            "at least one action is required per rule, legacy Prefix included: expected "
            + $"('InvalidRequest', {Py.Repr(Message)}), got {S3Fidelity.Repr(got)}");

        // Effect absent: the refused write replaced nothing.
        await S3LcpFidelity.AssertUnchanged(s3, bucket, before);
    }
}
