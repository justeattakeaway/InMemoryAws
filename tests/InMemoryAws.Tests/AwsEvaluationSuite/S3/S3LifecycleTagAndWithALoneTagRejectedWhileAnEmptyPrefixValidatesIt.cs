// Translated from behavioral/s3/check_s3_lifecycle_tag_and_with_a_lone_tag_rejected_while_an_empty_prefix_validates_it.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3LctFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lifecycle-tag-and-with-a-lone-tag-rejected-while-an-empty-prefix-validates-it</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3LifecycleTagAndWithALoneTagRejectedWhileAnEmptyPrefixValidatesIt
{
    /// <summary>
    /// And holding a single tag and nothing else is MalformedXML; the same tag beside an empty Prefix
    /// is accepted. And is a conjunction requiring at least two predicates, and an empty <c>Prefix</c>
    /// still counts as one (the shape CloudFormation writes for a one-tag <c>TagFilters</c>).
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lifecycle-tag-and-with-a-lone-tag-rejected-while-an-empty-prefix-validates-it")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await NewBucket(ctx);

        var lone = Expiring("lone", AndFilter(null, ShouldDelete()), 1);
        var (code, _) = await Error(() => PutRules(s3, bucket, lone), "the call succeeded; real AWS rejects it, so there is no error code");
        Ensure(code == "MalformedXML", $"And with a single tag and no other predicate must be refused MalformedXML; got {Py.Repr(code)}");
        var body = await Read(s3, bucket);
        Ensure(
            Py.Equal(body, new Dictionary<string, object?> { ["_error"] = "NoSuchLifecycleConfiguration" }),
            $"the refused put must have stored nothing; the bucket reads {Py.Repr(body)}");

        // Positive control: one extra predicate — an EMPTY prefix — makes the conjunction valid.
        var valid = Expiring("lone-with-prefix", AndFilter(string.Empty, ShouldDelete()), 1);
        await PutRules(s3, bucket, valid);
        var stored = await AwaitRules(s3, bucket, ["lone-with-prefix"], "the empty-prefix And rule is readable");
        Ensure(
            Py.Equal(stored, Want(valid)),
            $"And{{Prefix:'', Tags:[one]}} must be accepted and read back with the empty Prefix kept; read {Py.Repr(stored)}");
    }
}
