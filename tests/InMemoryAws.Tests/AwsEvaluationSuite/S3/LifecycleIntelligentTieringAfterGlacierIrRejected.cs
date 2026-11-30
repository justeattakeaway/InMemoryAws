// Translated from behavioral/s3/check_lifecycle_intelligent_tiering_after_glacier_ir_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.lifecycle-intelligent-tiering-after-glacier-ir-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class LifecycleIntelligentTieringAfterGlacierIrRejected
{
    private const string Check = "lifecycle-intelligent-tiering-after-glacier-ir-rejected";
    private const string Prefix = "instant/";

    /// <summary>
    /// GLACIER_IR sits below INTELLIGENT_TIERING in the lifecycle waterfall: the order
    /// INTELLIGENT_TIERING then GLACIER_IR is stored, the reverse order is refused on PUT.
    /// </summary>
    [Test]
    [DisplayName("s3.lifecycle-intelligent-tiering-after-glacier-ir-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-lcit3-");

        (int, string)[] downhill = [(30, "INTELLIGENT_TIERING"), (120, "GLACIER_IR")];
        await S3Fidelity.PutLifecycle(s3, bucket, S3Fidelity.TransitionRule("instant-retrieval", Prefix, downhill));
        var stored = await S3Fidelity.StoredTransitions(s3, bucket);
        Ensure(stored.SequenceEqual(downhill), $"INTELLIGENT_TIERING then GLACIER_IR was stored as {Py.Repr(stored)}");

        var got = await S3Fidelity.ErrorPair(
            () => S3Fidelity.PutLifecycle(s3, bucket, S3Fidelity.TransitionRule("instant-retrieval", Prefix, [(30, "GLACIER_IR"), (120, "INTELLIGENT_TIERING")])),
            "expected a refusal, S3 answered");
        (string?, string?) want = (
            "InvalidArgument",
            $"'Days' in the 'Transition' action for StorageClass 'GLACIER_IR' for filter '(prefix={Prefix})' must be greater than 'Days' in the 'Transition' action for "
            + $"StorageClass 'INTELLIGENT_TIERING' for filter '(prefix={Prefix})'");
        Ensure(got == want, $"GLACIER_IR then INTELLIGENT_TIERING returned {S3Fidelity.Repr(got)}; wanted {S3Fidelity.Repr(want)}");

        var unchanged = await S3Fidelity.StoredTransitions(s3, bucket);
        Ensure(unchanged.SequenceEqual(downhill), $"a refused PUT left the transitions as {Py.Repr(unchanged)}");
    }
}
