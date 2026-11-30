// Translated from behavioral/s3/check_s3_lifecycle_tag_duplicate_tag_keys_in_and_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3LctFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lifecycle-tag-duplicate-tag-keys-in-and-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3LifecycleTagDuplicateTagKeysInAndRejected
{
    /// <summary>S3's fixed message for an And.Tags list carrying the same Key more than once.</summary>
    private const string DuplicateTagKeysMessage = "Duplicate Tag Keys are not allowed.";

    /// <summary>
    /// Two And.Tags entries with the same Key are refused InvalidRequest: no object can carry both
    /// values of one key, so the document is rejected outright rather than stored as a rule matching
    /// nothing. The control is the same filter with two distinct keys.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lifecycle-tag-duplicate-tag-keys-in-and-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await NewBucket(ctx);

        // Positive control first, so the refusal below is judged against a bucket that demonstrably
        // accepts the neighbouring valid document — and so "effect absent" has a state to compare to.
        var before = await PutControl(s3, bucket, Expiring("two-keys", AndFilter(null, ShouldDelete(), S3Fidelity.LifecycleTag("team", "orders")), 1));

        // Break exactly one thing.
        var broken = Expiring("same-key", AndFilter(null, ShouldDelete(), S3Fidelity.LifecycleTag("shouldDelete", "false")), 1);
        var (code, message) = await Error(() => PutRules(s3, bucket, broken));
        Ensure(code == "InvalidRequest", $"And.Tags repeating a Key must be refused InvalidRequest; got {Py.Repr(code)}");
        Ensure(message == DuplicateTagKeysMessage, $"the InvalidRequest must carry S3's own duplicate-tag-keys message; got {Py.Repr(message)}");
        await AssertUntouched(s3, bucket, before);
    }
}
