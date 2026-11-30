// Translated from behavioral/s3/check_s3_lifecycle_tag_rule_with_a_tag_filter_and_no_action_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3LctFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lifecycle-tag-rule-with-a-tag-filter-and-no-action-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3LifecycleTagRuleWithATagFilterAndNoActionRejected
{
    /// <summary>
    /// A DISABLED rule naming a tag filter but no action is refused InvalidRequest too: Status decides
    /// whether a valid rule fires, not whether the document is valid.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lifecycle-tag-rule-with-a-tag-filter-and-no-action-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        const string noActionMessage = "At least one action needs to be specified in a rule";
        var bucket = await NewBucket(ctx);

        // Positive control first, and DISABLED — so the refusal below cannot be explained away as
        // "the rule would never run anyway": the validator must still accept a disabled, action-bearing
        // rule before the broken one is judged against it.
        var before = await PutControl(s3, bucket, Expiring("acts", TagFilter(ShouldDelete()), 1, "Disabled"));

        // Break exactly one thing: drop the action, keep Status Disabled.
        var broken = new LifecycleRule { Id = "idle", Status = LifecycleRuleStatus.Disabled, Filter = TagFilter(ShouldDelete()) };
        var error = await Error(() => PutRules(s3, bucket, broken), "the call succeeded; real AWS rejects it, so there is no error code");
        Ensure(error.Code == "InvalidRequest", $"a disabled rule with no action must be refused InvalidRequest; got {S3Fidelity.Repr(error)}");
        Ensure(error.Message == noActionMessage, $"expected the message {Py.Repr(noActionMessage)}, got {Py.Repr(error.Message)}");
        await AssertUntouched(s3, bucket, before);
    }
}
