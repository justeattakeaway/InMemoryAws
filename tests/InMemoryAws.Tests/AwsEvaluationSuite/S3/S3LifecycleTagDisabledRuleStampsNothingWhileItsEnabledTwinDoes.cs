// Translated from behavioral/s3/check_s3_lifecycle_tag_disabled_rule_stamps_nothing_while_its_enabled_twin_does.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3LctFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lifecycle-tag-disabled-rule-stamps-nothing-while-its-enabled-twin-does</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3LifecycleTagDisabledRuleStampsNothingWhileItsEnabledTwinDoes
{
    /// <summary>
    /// A Disabled tag rule is stored unchanged but stamps nothing, while its Enabled twin in another
    /// bucket stamps; an Enabled control rule beside it is the barrier before asserting the absence.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lifecycle-tag-disabled-rule-stamps-nothing-while-its-enabled-twin-does")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var offBucket = await NewBucket(ctx);
        var onBucket = await NewBucket(ctx);
        var control = Expiring("control", TagFilter(S3Fidelity.LifecycleTag("keep", "no")), 2);
        var subject = Expiring("subject", TagFilter(ShouldDelete()), 1, "Disabled");
        await PutRules(s3, offBucket, control, subject);

        // A twin bucket rather than an in-place re-enable: an updated configuration can take minutes
        // to reach the object view.
        await PutRules(s3, onBucket, Expiring("subject", TagFilter(ShouldDelete()), 1));
        var stored = (await AwaitRules(s3, offBucket, ["control", "subject"], "both rules readable"))
            .ToDictionary(r => (string)r["ID"]!, StringComparer.Ordinal);
        Ensure(
            Py.Equal(stored["subject"], S3Fidelity.Boto(subject)),
            $"the Disabled rule must read back Disabled and otherwise unchanged; read {Py.Repr(stored["subject"])}");
        await AwaitRules(s3, onBucket, ["subject"], "the enabled twin is readable");
        foreach (var bucket in new[] { offBucket, onBucket })
        {
            await PutObject(s3, bucket, "subject", "shouldDelete=true");
        }

        await PutObject(s3, offBucket, "control", "keep=no");

        await AwaitRuleId(s3, offBucket, "control", "control"); // the barrier
        var on = await AwaitRuleId(s3, onBucket, "subject", "subject"); // the twin proves the filter
        Ensure(RuleOf(on) == "subject", $"the Enabled twin must stamp: {Py.Repr(on)}");
        var off = await Expiration(s3, offBucket, "subject");
        Ensure(
            off is null,
            $"a Disabled rule must stamp nothing, while its Enabled twin stamps {Py.Repr(on)}; the object under "
            + $"the Disabled rule reports {Py.Repr(off)}");
    }
}
