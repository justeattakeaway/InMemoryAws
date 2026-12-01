// Translated from behavioral/s3/check_lifecycle_intelligent_tiering_after_one_zone_ia_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.lifecycle-intelligent-tiering-after-one-zone-ia-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class LifecycleIntelligentTieringAfterOneZoneIaRejected
{
    private const string Check = "lifecycle-intelligent-tiering-after-one-zone-ia-rejected";
    private const string Prefix = "archive/";

    /// <summary>
    /// A lifecycle rule may move objects into INTELLIGENT_TIERING from STANDARD_IA but not from
    /// ONEZONE_IA: the waterfall order is enforced on PUT and a refused rule leaves the stored one.
    /// </summary>
    [Test]
    [DisplayName("s3.lifecycle-intelligent-tiering-after-one-zone-ia-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-lcit1-");

        (int, string)[] allowed = [(30, "STANDARD_IA"), (60, "INTELLIGENT_TIERING")];
        await S3Fidelity.PutLifecycle(s3, bucket, S3Fidelity.TransitionRule("waterfall", Prefix, allowed));
        var first = await S3Fidelity.StoredTransitions(s3, bucket);
        Ensure(first.SequenceEqual(allowed), $"STANDARD_IA then INTELLIGENT_TIERING read back as {Py.Repr(await S3Fidelity.StoredTransitions(s3, bucket))}");

        var got = await S3Fidelity.ErrorPair(
            () => S3Fidelity.PutLifecycle(s3, bucket, S3Fidelity.TransitionRule("waterfall", Prefix, [(30, "ONEZONE_IA"), (60, "INTELLIGENT_TIERING")])),
            "the configuration was accepted, answer");
        (string?, string?) want = (
            "InvalidArgument",
            $"'Days' in the 'Transition' action for StorageClass 'ONEZONE_IA' for filter '(prefix={Prefix})' must be greater than 'Days' in the 'Transition' action for "
            + $"StorageClass 'INTELLIGENT_TIERING' for filter '(prefix={Prefix})'");
        Ensure(got == want, $"ONEZONE_IA then INTELLIGENT_TIERING answered {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(want)}");

        var after = await S3Fidelity.StoredTransitions(s3, bucket);
        Ensure(after.SequenceEqual(allowed), $"the refused rule changed the stored transitions to {Py.Repr(after)}");
    }
}
