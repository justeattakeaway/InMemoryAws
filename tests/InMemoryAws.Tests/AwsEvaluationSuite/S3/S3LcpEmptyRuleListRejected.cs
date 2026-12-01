// Translated from behavioral/s3/check_s3_lcp_empty_rule_list_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lcp-empty-rule-list-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3LcpEmptyRuleListRejected
{
    /// <summary>
    /// A configuration with an empty Rules list is refused MalformedXML, not treated as clearing the
    /// policy, and the bucket's existing configuration survives the refused write.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lcp-empty-rule-list-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3LcpFidelity.MakeBucket(ctx);

        // Positive control: a valid configuration lands and settles, so the refusal below is about the
        // one broken field and not about the bucket or the API.
        var before = await S3LcpFidelity.PutControl(s3, bucket, [S3LcpFidelity.KeepControl()]);

        var got = await S3LcpFidelity.Error(() => S3Fidelity.PutLifecycle(s3, bucket));
        Ensure(
            got == S3Fidelity.SchemaRefusal,
            "an empty Rules list violates the schema (DeleteBucketLifecycle is the clearing call): "
            + $"expected ('MalformedXML', {Py.Repr(S3Fidelity.SchemaRefusalMessage)}), got {S3Fidelity.Repr(got)}");

        // Effect absent: the refused write replaced nothing.
        await S3LcpFidelity.AssertUnchanged(s3, bucket, before);
    }
}
