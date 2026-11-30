// Translated from behavioral/s3/check_s3_lifecycle_filter_shapes_round_trip_as_submitted.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lifecycle-filter-shapes-round-trip-as-submitted</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3LifecycleFilterShapesRoundTripAsSubmitted
{
    /// <summary>
    /// GetBucketLifecycleConfiguration returns each rule's Filter in the shape it was submitted
    /// (Filter.Prefix stays Filter.Prefix, Filter.And keeps its Tags list) and adds no key the rule
    /// did not carry, such as an Expiration or Transitions.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lifecycle-filter-shapes-round-trip-as-submitted")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-lifecycle-");

        LifecycleRule[] submitted =
        [
            S3Fidelity.TransitionRule("reports-to-glacier", "reports/", [(90, "GLACIER")]),
            new()
            {
                Id = "tagged-archive-expiry",
                Status = LifecycleRuleStatus.Enabled,
                Filter = new LifecycleFilter { And = new LifecycleRuleAndOperator { Prefix = "archive/", Tags = [S3Fidelity.LifecycleTag("ReportType", "analysis")] } },
                Expiration = new LifecycleRuleExpiration { Days = 365 },
            },
        ];
        await S3Fidelity.PutLifecycle(s3, bucket, submitted);

        // PutBucketLifecycleConfiguration is eventually consistent: the first GET can still raise
        // NoSuchLifecycleConfiguration. Poll to the expected CARDINALITY before touching any rule, so an
        // emulator that stored nothing cannot pass by making the loop below iterate zero times.
        var rules = await S3LctFidelity.Poll(
            () => GetRules(s3, bucket),
            r => r.Count == submitted.Length,
            $"{bucket} reports {submitted.Length} lifecycle rules",
            timeoutS: 60.0);
        var byId = rules.ToDictionary(r => (string)r["ID"]!, StringComparer.Ordinal);
        var ids = byId.Keys.Order(StringComparer.Ordinal).ToList();
        Ensure(ids.SequenceEqual(["reports-to-glacier", "tagged-archive-expiry"]), $"expected both submitted rule IDs back, got {Py.Repr(ids)}");

        // --- rule 1: a Filter.Prefix stays a Filter.Prefix, and gains no deprecated top-level Prefix.
        var got = byId["reports-to-glacier"];
        Ensure(
            Py.Equal(got.GetValueOrDefault("Filter"), new Dictionary<string, object?> { ["Prefix"] = "reports/" }),
            "rule submitted with Filter={'Prefix': 'reports/'} came back as "
            + $"{Py.Repr(got.GetValueOrDefault("Filter"))} -- the filter shape was not preserved");
        Ensure(
            !got.ContainsKey("Prefix"),
            $"rule came back carrying a legacy top-level Prefix={Py.Repr(got.GetValueOrDefault("Prefix"))}; it was submitted "
            + "in the v2 Filter form and S3 does not add the v1 key");
        var transitions = got.GetValueOrDefault("Transitions") ?? new List<object?>();
        Ensure(
            Py.Equal(transitions, new List<object?> { new Dictionary<string, object?> { ["Days"] = 90, ["StorageClass"] = "GLACIER" } }),
            $"the GLACIER transition did not round-trip: {Py.Repr(transitions)}");
        Ensure(
            !got.ContainsKey("Expiration"),
            "rule declared no Expiration but GetBucketLifecycleConfiguration returned "
            + $"{Py.Repr(got.GetValueOrDefault("Expiration"))} -- an omission was filled in, which changes when objects die");

        // --- rule 2: a Filter.And stays an And, with Tags still a LIST of maps (emulators flatten).
        var got2 = byId["tagged-archive-expiry"];
        var andBlock = (got2.GetValueOrDefault("Filter") as Dictionary<string, object?>)?.GetValueOrDefault("And") as Dictionary<string, object?>;
        Ensure(
            andBlock is not null,
            $"rule submitted with Filter.And came back with Filter={Py.Repr(got2.GetValueOrDefault("Filter"))} -- the "
            + "composite filter was rewritten");
        Ensure(
            (string?)andBlock!.GetValueOrDefault("Prefix") == "archive/",
            $"Filter.And.Prefix is {Py.Repr(andBlock.GetValueOrDefault("Prefix"))}, expected 'archive/'");
        var tags = andBlock.GetValueOrDefault("Tags");
        Ensure(
            Py.Equal(tags, new List<object?> { new Dictionary<string, object?> { ["Key"] = "ReportType", ["Value"] = "analysis" } }),
            $"Filter.And.Tags should stay a list of one Key/Value map, got {Py.Repr(tags)}");
        Ensure(
            Py.Equal(got2.GetValueOrDefault("Expiration"), new Dictionary<string, object?> { ["Days"] = 365 }),
            $"the 365-day Expiration did not round-trip: {Py.Repr(got2.GetValueOrDefault("Expiration"))}");
        Ensure(!got2.ContainsKey("Transitions"), $"rule declared no Transitions but got {Py.Repr(got2.GetValueOrDefault("Transitions"))} back");
    }

    /// <summary><c>_get_rules</c>: the bucket's lifecycle rules, or none while the configuration is not yet readable.</summary>
    private static async Task<List<Dictionary<string, object?>>> GetRules(IAmazonS3 s3, string bucket)
    {
        var (rules, code) = await S3Fidelity.LifecycleRules(s3, bucket);
        return rules ?? (code == "NoSuchLifecycleConfiguration" ? [] : throw Fail($"GetBucketLifecycleConfiguration raised {code}"));
    }
}
