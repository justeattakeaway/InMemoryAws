// Translated from behavioral/s3/check_lifecycle_expiration_not_after_last_transition_in_one_rule_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.lifecycle-expiration-not-after-last-transition-in-one-rule-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class LifecycleExpirationNotAfterLastTransitionInOneRuleRejected
{
    private const string Check = "lifecycle-expiration-not-after-last-transition-in-one-rule-rejected";

    /// <summary>
    /// A lifecycle rule whose expiration falls on the day of its last transition is refused and
    /// stores nothing; one day later is its legal neighbour and is stored with both transitions.
    /// </summary>
    [Test]
    [DisplayName("s3.lifecycle-expiration-not-after-last-transition-in-one-rule-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-lc-order-");

        var got = await S3Fidelity.ErrorPair(() => S3Fidelity.PutLifecycle(s3, bucket, Rule(90)), "expected the call to be refused, but it succeeded");
        Ensure(
            got == ("InvalidArgument", "'Days' in the Expiration action for filter '(prefix=reports/)' must be greater than 'Days' in the Transition action"),
            $"an expiration on the last transition's day gave {S3Fidelity.Repr(got)}");

        var absent = await S3Fidelity.LifecycleRefusal(ctx, bucket);
        Ensure(absent == S3Fidelity.NoLifecycle, $"after the refused put, GetBucketLifecycleConfiguration answered {S3Fidelity.Repr(absent)}");

        await S3Fidelity.PutLifecycle(s3, bucket, Rule(91));
        var stored = await S3Fidelity.StoredLifecycleRules(s3, bucket);
        Ensure(stored.Count == 1, $"expected the one rule stored, got {Py.Repr(stored)}");
        var wantExpiration = new Dictionary<string, object?> { ["Days"] = 91 };
        Ensure(Py.Equal(stored[0]["Expiration"], wantExpiration), $"stored expiration is {Py.Repr(stored[0]["Expiration"])}");
        var days = ((List<Dictionary<string, object?>>)stored[0]["Transitions"]!).Select(t => (int)t["Days"]!).Order().ToList();
        Ensure(days.SequenceEqual([30, 90]), $"stored transition days are {Py.Repr(days)}");
    }

    private static LifecycleRule Rule(int expireDays) => new()
    {
        Id = "archive-then-drop",
        Status = LifecycleRuleStatus.Enabled,
        Filter = new LifecycleFilter { Prefix = "reports/" },
        Transitions =
        [
            new LifecycleTransition { Days = 30, StorageClass = S3StorageClass.StandardInfrequentAccess },
            new LifecycleTransition { Days = 90, StorageClass = S3StorageClass.Glacier },
        ],
        Expiration = new LifecycleRuleExpiration { Days = expireDays },
    };
}
