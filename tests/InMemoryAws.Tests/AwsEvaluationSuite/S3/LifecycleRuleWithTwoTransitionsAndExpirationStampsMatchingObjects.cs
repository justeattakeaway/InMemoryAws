// Translated from behavioral/s3/check_lifecycle_rule_with_two_transitions_and_expiration_stamps_matching_objects.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.lifecycle-rule-with-two-transitions-and-expiration-stamps-matching-objects</summary>
[Category("AwsEvaluationSuite")]
public sealed class LifecycleRuleWithTwoTransitionsAndExpirationStampsMatchingObjects
{
    private const string Check = "lifecycle-rule-with-two-transitions-and-expiration-stamps-matching-objects";
    private const string RuleId = "tier-then-expire";
    private const int ExpireDays = 365;

    /// <summary>
    /// One lifecycle rule holds two transitions to different storage classes plus an expiration;
    /// an object under its prefix is stamped with that rule's expiry date, and one outside it is not.
    /// </summary>
    [Test]
    [DisplayName("s3.lifecycle-rule-with-two-transitions-and-expiration-stamps-matching-objects")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-lc-tier-");

        await S3Fidelity.PutLifecycle(s3, bucket, new LifecycleRule
        {
            Id = RuleId,
            Status = LifecycleRuleStatus.Enabled,
            Filter = new LifecycleFilter { Prefix = "logs/" },
            Transitions =
            [
                new LifecycleTransition { Days = 30, StorageClass = S3StorageClass.StandardInfrequentAccess },
                new LifecycleTransition { Days = 90, StorageClass = S3StorageClass.Glacier },
            ],
            Expiration = new LifecycleRuleExpiration { Days = ExpireDays },
        });

        var want = (object?)(
            new List<object?> { RuleId },
            new List<object?> { (30, "STANDARD_IA"), (90, "GLACIER") },
            new Dictionary<string, object?> { ["Days"] = ExpireDays });
        var read = await S3Fidelity.PollLifecycleRules(s3, bucket, r => Py.Equal(RuleSummary(r), want), Deadline(ctx));
        Ensure(Py.Equal(RuleSummary(read), want), $"the stored lifecycle rule reads {Py.Repr(RuleSummary(read))}, expected {Py.Repr(want)}");

        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "logs/app.log", ContentBody = "in scope\n" });
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "data/app.log", ContentBody = "out of scope\n" });

        var (head, other) = await PollHeads(ctx, s3, bucket, "logs/app.log", "data/app.log");
        // Read in the same pass that found the in-scope stamp, so the prefix alone decides.
        Ensure(other.Expiration is null, $"an object outside the rule's prefix carries Expiration {Py.Repr(other.Expiration)}");
        var match = S3Fidelity.ExpirationHeaderForm.Match(head.Expiration!);
        Ensure(match.Success, $"Expiration header {Py.Repr(head.Expiration)} does not have the documented shape");
        var (expiry, rule) = S3Fidelity.ExpirationStamp(head.Expiration)!.Value;
        var expected = S3Fidelity.NextMidnightAfter(head.LastModified, ExpireDays);
        Ensure(
            (expiry, rule) == (expected, RuleId),
            $"logs/app.log expires {expiry:O} under {Py.Repr(rule)}; expected {expected:O} under {Py.Repr(RuleId)}");
    }

    /// <summary><c>_deadline</c>: seconds under the remaining budget, never below a 15 s floor.</summary>
    private static double Deadline(FidelityContext ctx) => Math.Max(15.0, Math.Min(120.0, ctx.TimeLeftSeconds - 20.0));

    /// <summary><c>_rule_summary</c>: (ids, sorted transitions, expiration) of the stored rules.</summary>
    private static object? RuleSummary(object? read)
    {
        if (read is not List<Dictionary<string, object?>> rules)
        {
            return null;
        }

        if (rules.Count != 1)
        {
            return (rules.Select(r => r.GetValueOrDefault("ID")).ToList(), (object?)null, (object?)null);
        }

        var rule = rules[0];
        var transitions = ((List<Dictionary<string, object?>>?)rule.GetValueOrDefault("Transitions") ?? [])
            .Select(t => ((int)t["Days"]!, (string)t["StorageClass"]!)).Order().Select(t => (object?)t).ToList();
        return (new List<object?> { rule.GetValueOrDefault("ID") }, transitions, rule.GetValueOrDefault("Expiration"));
    }

    /// <summary><c>_poll_heads</c>: HeadObject on both keys in one pass until the in-scope one carries Expiration.</summary>
    private static async Task<((DateTime LastModified, string? Expiration) Inside, (DateTime LastModified, string? Expiration) Outside)> PollHeads(
        FidelityContext ctx, AmazonS3Client s3, string bucket, string inScope, string outOfScope)
    {
        var deadline = Deadline(ctx);
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var inside = await S3Fidelity.HeadWithExpiration(s3, bucket, inScope);
            var outside = await S3Fidelity.HeadWithExpiration(s3, bucket, outOfScope);
            if (!string.IsNullOrEmpty(inside.Expiration))
            {
                return ((inside.LastModified, inside.Expiration), (outside.LastModified, outside.Expiration));
            }

            if (clock.Elapsed.TotalSeconds > deadline)
            {
                throw Fail($"HeadObject on {Py.Repr(inScope)} never carried an Expiration header");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
