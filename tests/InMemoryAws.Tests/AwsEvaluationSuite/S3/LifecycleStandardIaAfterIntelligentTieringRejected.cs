// Translated from behavioral/s3/check_lifecycle_standard_ia_after_intelligent_tiering_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.lifecycle-standard-ia-after-intelligent-tiering-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class LifecycleStandardIaAfterIntelligentTieringRejected
{
    private const string Check = "lifecycle-standard-ia-after-intelligent-tiering-rejected";
    private const string Prefix = "tiered/";

    /// <summary>
    /// Objects leave INTELLIGENT_TIERING by lifecycle only to colder classes: ONEZONE_IA is accepted
    /// after it, STANDARD_IA is refused on PUT and the stored rule is kept.
    /// </summary>
    [Test]
    [DisplayName("s3.lifecycle-standard-ia-after-intelligent-tiering-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-lcit2-");

        (int, string)[] legal = [(30, "INTELLIGENT_TIERING"), (60, "ONEZONE_IA")];
        await S3Fidelity.PutLifecycle(s3, bucket, S3Fidelity.TransitionRule("it-exit", Prefix, legal));
        var first = await S3Fidelity.StoredTransitions(s3, bucket);
        Ensure(first.SequenceEqual(legal), $"INTELLIGENT_TIERING then ONEZONE_IA was stored as {Py.Repr(first)}");

        var got = await S3Fidelity.ErrorPair(
            () => S3Fidelity.PutLifecycle(s3, bucket, S3Fidelity.TransitionRule("it-exit", Prefix, [(30, "INTELLIGENT_TIERING"), (60, "STANDARD_IA")])),
            "S3 accepted the configuration");
        (string?, string?) expected = (
            "InvalidArgument",
            $"'Days' in the 'Transition' action for StorageClass 'INTELLIGENT_TIERING' for filter '(prefix={Prefix})' must be greater than 'Days' in the 'Transition' action for "
            + $"StorageClass 'STANDARD_IA' for filter '(prefix={Prefix})'");
        Ensure(got == expected, $"INTELLIGENT_TIERING then STANDARD_IA gave {S3Fidelity.Repr(got)}, not {S3Fidelity.Repr(expected)}");

        var kept = await S3Fidelity.StoredTransitions(s3, bucket);
        Ensure(kept.SequenceEqual(legal), $"after the refusal the bucket's transitions are {Py.Repr(kept)}, not {Py.Repr(legal)}");
    }
}
