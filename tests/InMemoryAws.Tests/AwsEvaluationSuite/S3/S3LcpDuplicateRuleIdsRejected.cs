// Translated from behavioral/s3/check_s3_lcp_duplicate_rule_ids_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lcp-duplicate-rule-ids-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3LcpDuplicateRuleIdsRejected
{
    private const string BadMessage = "Rule ID must be unique. Found same ID for more than one rule";

    /// <summary>
    /// A Disabled rule reusing a non-adjacent Enabled rule's ID is refused InvalidArgument with the
    /// exact message, and the bucket's existing three-rule configuration survives the refused write.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lcp-duplicate-rule-ids-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3LcpFidelity.MakeBucket(ctx);

        // Positive control: a valid three-rule configuration lands and settles, so the refusal below
        // is about the one reused ID and not about the bucket, the rule count or the API.
        var before = await S3LcpFidelity.PutControl(s3, bucket, Rules("c-paused"));

        // The ONE thing broken relative to the control: the Disabled rule's ID collides with the first,
        // Enabled rule two slots away -- not its neighbour, and not matched on action type or Status.
        var got = await S3LcpFidelity.Error(() => S3Fidelity.PutLifecycle(s3, bucket, Rules("a-transition")));
        Ensure(
            got == ("InvalidArgument", BadMessage),
            "a disabled rule reusing an earlier enabled rule's ID two slots away must be refused: "
            + $"expected ('InvalidArgument', {Py.Repr(BadMessage)}), got {S3Fidelity.Repr(got)}");

        // Effect absent: the refused write replaced nothing.
        await S3LcpFidelity.AssertUnchanged(s3, bucket, before);
    }

    /// <summary>The three rules, the third (Disabled) one under <paramref name="thirdId"/>.</summary>
    private static LifecycleRule[] Rules(string thirdId) =>
    [
        new()
        {
            Id = "a-transition",
            Status = LifecycleRuleStatus.Enabled,
            Filter = new LifecycleFilter { Prefix = "a/" },
            Transitions = [new LifecycleTransition { Days = 30, StorageClass = S3StorageClass.Glacier }],
        },
        S3LcpFidelity.Expiring("b-expire", "b/", 10),
        S3LcpFidelity.Expiring(thirdId, "c/", 5, "Disabled"),
    ];
}
