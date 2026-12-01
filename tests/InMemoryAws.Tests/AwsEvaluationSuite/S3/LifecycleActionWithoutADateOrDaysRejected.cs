// Translated from behavioral/s3/check_lifecycle_action_without_a_date_or_days_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.lifecycle-action-without-a-date-or-days-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class LifecycleActionWithoutADateOrDaysRejected
{
    private const string Check = "lifecycle-action-without-a-date-or-days-rejected";

    /// <summary>
    /// An Expiration or Transition naming no Date, no Days and no ExpiredObjectDeleteMarker is
    /// refused and leaves the stored rules as they were; each timing element alone is accepted.
    /// </summary>
    [Test]
    [DisplayName("s3.lifecycle-action-without-a-date-or-days-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-lcdate-");

        // A midnight-UTC date a year out: S3 accepts only midnight-UTC lifecycle dates.
        var today = FidelityTime.UtcNow.UtcDateTime.Date;
        var future = DateTime.SpecifyKind(today.AddDays(365), DateTimeKind.Utc);

        var byDays = Rule("by-days", expiration: new LifecycleRuleExpiration { Days = 30 });
        await S3Fidelity.PutLifecycle(s3, bucket, byDays);
        await RulesWhen(ctx, s3, bucket, S3Fidelity.BotoRules(byDays));

        var (code, message) = await S3Fidelity.ErrorPair(() => S3Fidelity.PutLifecycle(s3, bucket, Rule("bare-expiry", expiration: new LifecycleRuleExpiration())), "the configuration was accepted but should be refused");
        Ensure((code, message) == S3Fidelity.SchemaRefusal, $"an Expiration with no Date, Days or ExpiredObjectDeleteMarker gave {S3Fidelity.Repr((code, message))}");
        await RulesWhen(ctx, s3, bucket, S3Fidelity.BotoRules(byDays));

        (code, message) = await S3Fidelity.ErrorPair(
            () => S3Fidelity.PutLifecycle(s3, bucket, Rule("bare-transition", transitions: [new LifecycleTransition { StorageClass = S3StorageClass.Glacier }])),
            "the configuration was accepted but should be refused");
        Ensure((code, message) == S3Fidelity.SchemaRefusal, $"a Transition with a StorageClass but no Date or Days gave {S3Fidelity.Repr((code, message))}");
        await RulesWhen(ctx, s3, bucket, S3Fidelity.BotoRules(byDays));

        var markerOnly = Rule("marker-only", expiration: new LifecycleRuleExpiration { ExpiredObjectDeleteMarker = true });
        var dated = Rule(
            "dated",
            prefix: "dated/",
            expiration: new LifecycleRuleExpiration { Date = future },
            transitions: [new LifecycleTransition { Date = future.AddDays(-180), StorageClass = S3StorageClass.Glacier }]);
        await S3Fidelity.PutLifecycle(s3, bucket, markerOnly, dated);
        var rules = await RulesWhen(ctx, s3, bucket, S3Fidelity.BotoRules(markerOnly, dated));
        var expiration = (Dictionary<string, object?>)rules[1]["Expiration"]!;
        Ensure(Py.Equal(expiration["Date"], future), $"the dated Expiration read back as {Py.Repr(expiration)}, expected {Py.Repr(future)}");
    }

    private static LifecycleRule Rule(string id, string prefix = "archive/", LifecycleRuleExpiration? expiration = null, List<LifecycleTransition>? transitions = null) => new()
    {
        Id = id,
        Status = LifecycleRuleStatus.Enabled,
        Filter = new LifecycleFilter { Prefix = prefix },
        Expiration = expiration,
        Transitions = transitions,
    };

    /// <summary><c>_rules_when</c>: polls GetBucketLifecycleConfiguration until its rules equal <paramref name="want"/>; raises on timeout.</summary>
    private static async Task<List<Dictionary<string, object?>>> RulesWhen(FidelityContext ctx, IAmazonS3 s3, string bucket, List<Dictionary<string, object?>> want)
    {
        var budget = Math.Max(15.0, Math.Min(90.0, ctx.TimeLeftSeconds - 30));
        var seen = await S3Fidelity.PollLifecycleRules(s3, bucket, r => Py.Equal(r, want), budget);
        Ensure(Py.Equal(seen, want), $"lifecycle rules never became {Py.Repr(want)}; last read {Py.Repr(seen)}");
        return (List<Dictionary<string, object?>>)seen!;
    }
}
