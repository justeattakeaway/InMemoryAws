// Translated from behavioral/s3/check_lifecycle_filter_prefix_beside_object_size_rejected_until_wrapped_in_and.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.lifecycle-filter-prefix-beside-object-size-rejected-until-wrapped-in-and</summary>
[Category("AwsEvaluationSuite")]
public sealed class LifecycleFilterPrefixBesideObjectSizeRejectedUntilWrappedInAnd
{
    private const string Check = "lifecycle-filter-prefix-beside-object-size-rejected-until-wrapped-in-and";

    /// <summary>
    /// A lifecycle Filter holding Prefix and ObjectSizeGreaterThan as siblings is MalformedXML and
    /// stores nothing; the same two predicates inside And are accepted and read back as written.
    /// </summary>
    [Test]
    [DisplayName("s3.lifecycle-filter-prefix-beside-object-size-rejected-until-wrapped-in-and")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-lcand-");

        var got = await S3Fidelity.ErrorPair(() => S3Fidelity.PutLifecycle(s3, bucket, Rule("siblings", Siblings())), "expected a refusal, but the call succeeded");
        Ensure(got == S3Fidelity.SchemaRefusal, $"Prefix beside ObjectSizeGreaterThan answered {S3Fidelity.Repr(got)}");
        var absent = await S3Fidelity.LifecycleRefusal(ctx, bucket);
        Ensure(absent == S3Fidelity.NoLifecycle, $"after the refused put the lifecycle read answered {S3Fidelity.Repr(absent)}");

        var wrapped = new LifecycleFilter { And = new LifecycleRuleAndOperator { Prefix = "logs/", ObjectSizeGreaterThan = 2048 } };
        var prefixOnly = new LifecycleFilter { Prefix = "tmp/" };
        await S3Fidelity.PutLifecycle(s3, bucket, Rule("wrapped", wrapped), Rule("prefix-only", prefixOnly));
        var want = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["wrapped"] = S3Fidelity.Boto(wrapped),
            ["prefix-only"] = S3Fidelity.Boto(prefixOnly),
        };
        await FiltersConverge(ctx, s3, bucket, want);

        var again = await S3Fidelity.ErrorPair(() => S3Fidelity.PutLifecycle(s3, bucket, Rule("siblings", Siblings())), "expected a refusal, but the call succeeded");
        Ensure(again == S3Fidelity.SchemaRefusal, $"the sibling filter over a live configuration answered {S3Fidelity.Repr(again)}");
        var kept = await FiltersConverge(ctx, s3, bucket, want);
        Ensure(kept.Keys.Order(StringComparer.Ordinal).SequenceEqual(["prefix-only", "wrapped"]), $"a refused put replaced the rules: {Py.Repr(kept)}");
    }

    private static LifecycleFilter Siblings() => new() { Prefix = "logs/", ObjectSizeGreaterThan = 2048 };

    private static LifecycleRule Rule(string id, LifecycleFilter filter) => new()
    {
        Id = id,
        Status = LifecycleRuleStatus.Enabled,
        Filter = filter,
        Expiration = new LifecycleRuleExpiration { Days = 30 },
    };

    /// <summary><c>_filters_converge</c>: reads the stored rule filters until they equal <paramref name="want"/>.</summary>
    private static async Task<Dictionary<string, object?>> FiltersConverge(FidelityContext ctx, IAmazonS3 s3, string bucket, Dictionary<string, object?> want)
    {
        var budget = Math.Max(10.0, Math.Min(60.0, ctx.TimeLeftSeconds - 30.0));
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var rules = await S3Fidelity.StoredLifecycleRules(s3, bucket);
            var stored = rules.ToDictionary(r => (string)r["ID"]!, r => r["Filter"], StringComparer.Ordinal);
            if (Py.Equal(stored, want))
            {
                return stored;
            }

            if (clock.Elapsed.TotalSeconds > budget)
            {
                throw Fail($"stored filters {Py.Repr(stored)}, expected {Py.Repr(want)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
