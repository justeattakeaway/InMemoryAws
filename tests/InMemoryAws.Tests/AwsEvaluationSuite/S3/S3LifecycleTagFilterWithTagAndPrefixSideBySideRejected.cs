// Translated from behavioral/s3/check_s3_lifecycle_tag_filter_with_tag_and_prefix_side_by_side_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3LctFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lifecycle-tag-filter-with-tag-and-prefix-side-by-side-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3LifecycleTagFilterWithTagAndPrefixSideBySideRejected
{
    /// <summary>
    /// A Filter carrying Tag and Prefix as siblings is MalformedXML: combining predicates needs And.
    /// LifecycleRuleFilter is a union (Prefix, Tag, ObjectSize* or And, exactly one) and the XSD
    /// enforces it; the same two predicates wrapped in And are the accepted control.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lifecycle-tag-filter-with-tag-and-prefix-side-by-side-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await NewBucket(ctx);

        // Positive control first, so the refusal below is judged against a bucket that demonstrably
        // accepts the neighbouring valid document — and so "effect absent" has a state to compare to.
        var before = await PutControl(s3, bucket, Expiring("wrapped", AndFilter("x/", ShouldDelete(), S3Fidelity.LifecycleTag("team", "orders")), 1));

        // Break exactly one thing.
        var broken = Expiring("siblings", new LifecycleFilter { Tag = ShouldDelete(), Prefix = "x/" }, 1);
        var (code, message) = await Error(() => PutRules(s3, bucket, broken));
        Ensure(code == "MalformedXML", $"Tag and Prefix as siblings in one Filter must be refused MalformedXML; got {Py.Repr(code)}");
        Ensure(message == S3Fidelity.SchemaRefusalMessage, $"MalformedXML must carry S3's own schema-validation message; got {Py.Repr(message)}");
        await AssertUntouched(s3, bucket, before);
    }
}
