// Translated from behavioral/s3/check_lifecycle_empty_rule_list_rejected_and_live_rule_keeps_applying.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.lifecycle-empty-rule-list-rejected-and-live-rule-keeps-applying</summary>
[Category("AwsEvaluationSuite")]
public sealed class LifecycleEmptyRuleListRejectedAndLiveRuleKeepsApplying
{
    // The object view of a lifecycle change can lag its configuration read by minutes.
    private const double PropagationBudgetS = 600.0;
    private const string Key = "archive/report.csv";

    /// <summary>
    /// A lifecycle document with no Rule is refused MalformedXML, not taken as a clear: the stored
    /// rule still reads back and still stamps the object it applies to; DeleteBucketLifecycle clears it.
    /// </summary>
    [Test]
    [DisplayName("s3.lifecycle-empty-rule-list-rejected-and-live-rule-keeps-applying")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-lc-norules-");
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, ContentBody = "a,b\n1,2\n" });

        var live = Live();
        await S3Fidelity.PutLifecycle(s3, bucket, live);
        var deadline = Deadline(ctx, 60.0, PropagationBudgetS);
        var clock = FidelityTime.StartNew();
        var stored = await Until(clock, deadline, () => S3Fidelity.LifecycleRulesOrCode(s3, bucket), r => r is List<Dictionary<string, object?>>, "the one-rule configuration readable");
        var want = S3Fidelity.BotoRules(live);
        Ensure(Py.Equal(stored, want), $"the one-rule document must read back as sent; read {Py.Repr(stored)}");
        await Until(clock, deadline, () => RuleOn(s3, bucket, Key), rid => rid == live.Id, $"HeadObject of {Key} naming rule {Py.Repr(live.Id)}");

        var got = await S3Fidelity.ErrorPair(
            () => s3.PutLifecycleConfigurationAsync(new PutLifecycleConfigurationRequest { BucketName = bucket, Configuration = new LifecycleConfiguration { Rules = [] } }),
            "the call was expected to be refused but returned");
        Ensure(got == S3Fidelity.SchemaRefusal, $"an empty rule list must be refused ('MalformedXML', {Py.Repr(S3Fidelity.SchemaRefusalMessage)}); got {S3Fidelity.Repr(got)}");

        var kept = await S3Fidelity.LifecycleRulesOrCode(s3, bucket);
        Ensure(Py.Equal(kept, want), $"the refused empty document changed the stored rules to {Py.Repr(kept)}");
        var reads = new List<string?>();
        for (var i = 0; i < 3; i++)
        {
            reads.Add(await RuleOn(s3, bucket, Key));
        }

        Ensure(reads.All(r => r == live.Id), $"the object must stay stamped by {Py.Repr(live.Id)} after the refusal; read {Py.Repr(reads)}");

        // Clearing is DeleteBucketLifecycle's job; once it lands the object carries no expiration.
        await s3.DeleteLifecycleConfigurationAsync(new DeleteLifecycleConfigurationRequest { BucketName = bucket });
        var gone = await Until(clock, deadline, () => S3Fidelity.LifecycleRulesOrCode(s3, bucket), r => Equals(r, "NoSuchLifecycleConfiguration"), "GetBucketLifecycleConfiguration refusing once the configuration is deleted");
        Ensure(Equals(gone, "NoSuchLifecycleConfiguration"), $"after the delete the read gave {Py.Repr(gone)}");
        await Until(clock, deadline, () => RuleOn(s3, bucket, Key), rid => rid is null, $"HeadObject of {Key} carrying no expiration after the delete");
    }

    private static LifecycleRule Live() => new()
    {
        Id = "archive-expiry",
        Status = LifecycleRuleStatus.Enabled,
        Filter = new LifecycleFilter { Prefix = "archive/" },
        Expiration = new LifecycleRuleExpiration { Days = 5 },
    };

    /// <summary><c>_deadline</c>: seconds under the check's remaining budget, never below a floor.</summary>
    private static double Deadline(FidelityContext ctx, double floorS, double capS) => Math.Max(floorS, Math.Min(capS, ctx.TimeLeftSeconds - 30.0));

    /// <summary><c>_until</c>: reads until <paramref name="done"/> holds; raises naming the last read once the deadline passes.</summary>
    private static async Task<T> Until<T>(FidelityStopwatch clock, double deadline, Func<Task<T>> probe, Func<T, bool> done, string what)
    {
        while (true)
        {
            var value = await probe();
            if (done(value))
            {
                return value;
            }

            if (clock.Elapsed.TotalSeconds > deadline)
            {
                throw Fail($"{what}: still not observed; last read {Py.Repr(value)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary><c>_rule_on</c>: the rule id HeadObject's x-amz-expiration names for the key, or null.</summary>
    private static async Task<string?> RuleOn(AmazonS3Client s3, string bucket, string key) =>
        S3Fidelity.ExpirationStamp(await S3Fidelity.HeadExpiration(s3, bucket, key), "x-amz-expiration is not expiry-date/rule-id shaped; it")?.Rule;
}
