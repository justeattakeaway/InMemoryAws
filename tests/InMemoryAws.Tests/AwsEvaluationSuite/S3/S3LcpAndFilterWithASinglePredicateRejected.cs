// Translated from behavioral/s3/check_s3_lcp_and_filter_with_a_single_predicate_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lcp-and-filter-with-a-single-predicate-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3LcpAndFilterWithASinglePredicateRejected
{
    /// <summary>
    /// An And filter holding a single predicate (just a Prefix) is refused MalformedXML; And exists to
    /// combine two or more. The bucket's EXISTING configuration must survive the refused write untouched.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lcp-and-filter-with-a-single-predicate-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3LcpFidelity.MakeBucket(ctx);

        // Positive control: a valid configuration lands and settles, so the refusal below is about the
        // one broken field and not about the bucket or the API.
        var before = await S3LcpFidelity.PutControl(s3, bucket, [S3LcpFidelity.KeepControl()]);

        var got = await S3LcpFidelity.Error(() => S3Fidelity.PutLifecycle(s3, bucket, new LifecycleRule
        {
            Id = "lonely-and",
            Status = LifecycleRuleStatus.Enabled,
            Filter = new LifecycleFilter { And = new LifecycleRuleAndOperator { Prefix = "big/" } },
            Expiration = new LifecycleRuleExpiration { Days = 3 },
        }));
        var want = S3Fidelity.SchemaRefusal;
        Ensure(got == want, $"Filter.And with only a Prefix is not schema-valid: expected {S3Fidelity.Repr(want)}, got {S3Fidelity.Repr(got)}");

        // Effect absent: the refused write replaced nothing.
        await S3LcpFidelity.AssertUnchanged(s3, bucket, before);
    }
}
