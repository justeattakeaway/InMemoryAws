// Translated from behavioral/s3/check_lifecycle_rule_ids_differing_only_in_case_are_distinct.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.lifecycle-rule-ids-differing-only-in-case-are-distinct</summary>
[Category("AwsEvaluationSuite")]
public sealed class LifecycleRuleIdsDifferingOnlyInCaseAreDistinct
{
    private const string Check = "lifecycle-rule-ids-differing-only-in-case-are-distinct";
    private static readonly (string?, string?) DuplicateId = ("InvalidArgument", "Rule ID must be unique. Found same ID for more than one rule");

    /// <summary>
    /// Lifecycle rule IDs are unique by exact value: IDs differing only in letter case or a trailing
    /// space are stored as separate rules, while a byte-identical ID is refused and changes nothing.
    /// </summary>
    [Test]
    [DisplayName("s3.lifecycle-rule-ids-differing-only-in-case-are-distinct")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-lcid-");
        var budget = Math.Max(15.0, Math.Min(60.0, ctx.TimeLeftSeconds / 4));

        await S3Fidelity.PutLifecycle(s3, bucket, Rule("Expire-Logs", "logs/", 30), Rule("expire-logs", "tmp/", 7), Rule("expire-logs ", "cache/", 3));
        ctx.OnCleanup(() => s3.DeleteLifecycleConfigurationAsync(new DeleteLifecycleConfigurationRequest { BucketName = bucket }));
        List<(string, string, int)> want = [.. new[] { ("Expire-Logs", "logs/", 30), ("expire-logs", "tmp/", 7), ("expire-logs ", "cache/", 3) }.Order()];
        await Stored(s3, bucket, want, budget);

        var got = await S3Fidelity.ErrorPair(
            () => S3Fidelity.PutLifecycle(s3, bucket, Rule("expire-logs", "tmp/", 7), Rule("expire-logs", "scratch/", 1)),
            "the configuration was expected to be refused but was stored");
        Ensure(got == DuplicateId, $"two rules with one exact ID answered {S3Fidelity.Repr(got)}");

        var held = await Stored(s3, bucket, want, budget);
        Ensure(!held.Contains(("expire-logs", "scratch/", 1)), $"the refused rule was stored: {Py.Repr(held)}");
    }

    private static LifecycleRule Rule(string id, string prefix, int days) => new()
    {
        Id = id,
        Status = LifecycleRuleStatus.Enabled,
        Filter = new LifecycleFilter { Prefix = prefix },
        Expiration = new LifecycleRuleExpiration { Days = days },
    };

    /// <summary><c>_stored</c>: polls GetBucketLifecycleConfiguration until its (ID, prefix, days) rows equal <paramref name="want"/>.</summary>
    private static async Task<List<(string, string, int)>> Stored(IAmazonS3 s3, string bucket, List<(string, string, int)> want, double budgetS)
    {
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var rules = await S3Fidelity.StoredLifecycleRules(s3, bucket);
            List<(string, string, int)> rows = [.. rules.Select(r => (
                (string)r["ID"]!,
                (string)((Dictionary<string, object?>)r["Filter"]!)["Prefix"]!,
                (int)((Dictionary<string, object?>)r["Expiration"]!)["Days"]!)).Order()];
            if (rows.SequenceEqual(want))
            {
                return rows;
            }

            if (clock.Elapsed.TotalSeconds > budgetS)
            {
                throw Fail($"the stored lifecycle rules read {Py.Repr(rows)}, expected {Py.Repr(want)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }
}
