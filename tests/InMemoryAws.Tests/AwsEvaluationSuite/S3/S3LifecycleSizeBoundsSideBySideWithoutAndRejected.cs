// Translated from behavioral/s3/check_s3_lifecycle_size_bounds_side_by_side_without_and_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lifecycle-size-bounds-side-by-side-without-and-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3LifecycleSizeBoundsSideBySideWithoutAndRejected
{
    /// <summary>A fresh lifecycle configuration may read back late; each read polls to its condition.</summary>
    private const double ReadbackDeadlineS = 300.0;

    private const long Low = 1024;
    private const long High = 1048576;

    /// <summary>
    /// A lifecycle Filter holding ObjectSizeGreaterThan and ObjectSizeLessThan as siblings is refused
    /// MalformedXML; the same two bounds inside And are accepted, and the refusal stores nothing.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lifecycle-size-bounds-side-by-side-without-and-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-lcsize-");

        var rangeFilter = new LifecycleFilter { And = new LifecycleRuleAndOperator { ObjectSizeGreaterThan = Low, ObjectSizeLessThan = High } };
        await S3Fidelity.PutLifecycle(s3, bucket, Rule("ranged", rangeFilter));
        var stored = await RulesOnce(ctx, s3, bucket, ["ranged"]);
        Ensure(
            Py.Equal(stored[0]["Filter"], S3Fidelity.Boto(rangeFilter)),
            $"the And-wrapped size range should read back as sent; read {Py.Repr(stored[0]["Filter"])}");

        var bare = Rule("bare", new LifecycleFilter { ObjectSizeGreaterThan = Low, ObjectSizeLessThan = High });
        var got = await S3Fidelity.ErrorPair(() => S3Fidelity.PutLifecycle(s3, bucket, bare), "the configuration was accepted");
        Ensure(got == S3Fidelity.SchemaRefusal, $"two size bounds directly under Filter should be refused as malformed; got {S3Fidelity.Repr(got)}");

        var after = await Rules(s3, bucket);
        Ensure(
            after.Select(r => (string?)r.GetValueOrDefault("ID")).SequenceEqual(["ranged"]),
            $"the refused document must not replace the stored rule; rules now {Py.Repr(after)}");

        // The refused rule's single-bound neighbour is a legal Filter on its own.
        var singleFilter = new LifecycleFilter { ObjectSizeGreaterThan = Low };
        await S3Fidelity.PutLifecycle(s3, bucket, Rule("bare", singleFilter));
        var final = await RulesOnce(ctx, s3, bucket, ["bare"]);
        Ensure(
            Py.Equal(final[0]["Filter"], S3Fidelity.Boto(singleFilter)),
            $"the single-bound Filter should read back as sent; read {Py.Repr(final[0]["Filter"])}");
        await s3.DeleteLifecycleConfigurationAsync(new DeleteLifecycleConfigurationRequest { BucketName = bucket });
        await RulesOnce(ctx, s3, bucket, []);
        var absent = await S3Fidelity.LifecycleRefusal(ctx, bucket);
        Ensure(
            absent == S3Fidelity.NoLifecycle,
            $"after DeleteBucketLifecycle the configuration should be gone; got {S3Fidelity.Repr(absent)}");
    }

    private static LifecycleRule Rule(string id, LifecycleFilter filter) => new()
    {
        Id = id,
        Status = LifecycleRuleStatus.Enabled,
        Filter = filter,
        Expiration = new LifecycleRuleExpiration { Days = 2 },
    };

    /// <summary><c>_rules</c>: the stored rules, or none for NoSuchLifecycleConfiguration.</summary>
    private static async Task<List<Dictionary<string, object?>>> Rules(IAmazonS3 s3, string bucket)
    {
        var (rules, code) = await S3Fidelity.LifecycleRules(s3, bucket);
        return rules ?? (code == "NoSuchLifecycleConfiguration" ? [] : throw Fail($"GetBucketLifecycleConfiguration raised {code}"));
    }

    /// <summary><c>_rules_once</c>: polls the stored rules every 2 s until their IDs are <paramref name="ids"/>.</summary>
    private static async Task<List<Dictionary<string, object?>>> RulesOnce(FidelityContext ctx, IAmazonS3 s3, string bucket, string[] ids)
    {
        var budget = Math.Max(30.0, Math.Min(ReadbackDeadlineS, ctx.TimeLeftSeconds - 60.0));
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var rules = await Rules(s3, bucket);
            if (rules.Select(r => (string?)r.GetValueOrDefault("ID")).SequenceEqual(ids))
            {
                return rules;
            }

            if (clock.Elapsed.TotalSeconds > budget)
            {
                throw Fail($"stored rule ids never became {Py.Repr(ids.ToList())}; last read {Py.Repr(rules)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
