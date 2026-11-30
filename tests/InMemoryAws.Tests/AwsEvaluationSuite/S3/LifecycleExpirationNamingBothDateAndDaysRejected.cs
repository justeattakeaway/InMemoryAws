// Translated from behavioral/s3/check_lifecycle_expiration_naming_both_date_and_days_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.lifecycle-expiration-naming-both-date-and-days-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class LifecycleExpirationNamingBothDateAndDaysRejected
{
    private const string Check = "lifecycle-expiration-naming-both-date-and-days-rejected";
    private static readonly DateTime Midnight = new(2031, 3, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// One lifecycle Expiration action may name a Date or a Days count, never both: the pair
    /// is refused and nothing is stored, while each alone is accepted and read back.
    /// </summary>
    [Test]
    [DisplayName("s3.lifecycle-expiration-naming-both-date-and-days-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-lcdd-");

        var (code, message) = await S3Fidelity.ErrorPair(
            () => S3Fidelity.PutLifecycle(s3, bucket, Rule(new LifecycleRuleExpiration { Date = Midnight, Days = 30 })),
            "the call was accepted");
        Ensure((code, message) == S3Fidelity.SchemaRefusal, $"Expiration with Date and Days answered {S3Fidelity.Repr((code, message))}");

        (code, message) = await S3Fidelity.LifecycleRefusal(ctx, bucket);
        Ensure((code, message) == S3Fidelity.NoLifecycle, $"after the refused put the bucket's lifecycle read answered {S3Fidelity.Repr((code, message))}");

        var daysOnly = Rule(new LifecycleRuleExpiration { Days = 30 });
        await S3Fidelity.PutLifecycle(s3, bucket, daysOnly);
        var daysRules = await StoredRules(ctx, s3, bucket, S3Fidelity.Boto(daysOnly)["Expiration"]);
        Ensure(daysRules.Select(r => r.GetValueOrDefault("ID")).SequenceEqual(["expire-reports"]), $"the Days-only rule ids are {Py.Repr(daysRules.Select(r => r.GetValueOrDefault("ID")).ToList())}");

        var dateOnly = Rule(new LifecycleRuleExpiration { Date = Midnight });
        await S3Fidelity.PutLifecycle(s3, bucket, dateOnly);
        var dateRules = await StoredRules(ctx, s3, bucket, S3Fidelity.Boto(dateOnly)["Expiration"]);
        Ensure(dateRules.Select(r => r.GetValueOrDefault("ID")).SequenceEqual(["expire-reports"]), $"the stored rule ids are {Py.Repr(dateRules.Select(r => r.GetValueOrDefault("ID")).ToList())}");
    }

    private static LifecycleRule Rule(LifecycleRuleExpiration expiration) => new()
    {
        Id = "expire-reports",
        Filter = new LifecycleFilter { Prefix = "reports/" },
        Status = LifecycleRuleStatus.Enabled,
        Expiration = expiration,
    };

    /// <summary><c>_stored_rules</c>: the bucket's rules once a read shows <paramref name="expiration"/>.</summary>
    private static async Task<List<Dictionary<string, object?>>> StoredRules(FidelityContext ctx, IAmazonS3 s3, string bucket, object? expiration)
    {
        var budget = Math.Max(10.0, Math.Min(60.0, ctx.TimeLeftSeconds - 30.0));
        var want = new List<object?> { expiration };
        var read = await S3Fidelity.PollLifecycleRules(s3, bucket, r => Py.Equal(Expirations(r), want), budget, intervalS: 1.0);
        Ensure(Py.Equal(Expirations(read), want), $"the stored expiration never read back as {Py.Repr(expiration)}: {Py.Repr(Expirations(read))}");
        return (List<Dictionary<string, object?>>)read!;

        static object? Expirations(object? read) =>
            read is List<Dictionary<string, object?>> rules ? rules.Select(r => r.GetValueOrDefault("Expiration")).ToList() : read;
    }
}
