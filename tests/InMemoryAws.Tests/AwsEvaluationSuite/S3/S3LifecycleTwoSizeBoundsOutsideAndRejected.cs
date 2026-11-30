// Translated from behavioral/s3/check_s3_lifecycle_two_size_bounds_outside_and_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lifecycle-two-size-bounds-outside-and-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3LifecycleTwoSizeBoundsOutsideAndRejected
{
    /// <summary>Upper bound on waiting for a lifecycle put to become readable; reads are eventually consistent.</summary>
    private const double SettleCapS = 180.0;

    private const long Low = 2048;
    private const long High = 8192;

    /// <summary>
    /// A lifecycle Filter naming ObjectSizeGreaterThan and ObjectSizeLessThan directly is refused; a
    /// range of two conditions is accepted only wrapped in And, and the stored rules stay as they were.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lifecycle-two-size-bounds-outside-and-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-lcsz-");

        var wrapped = Rule("range-in-and", new LifecycleFilter { And = new LifecycleRuleAndOperator { ObjectSizeGreaterThan = Low, ObjectSizeLessThan = High } });
        await S3Fidelity.PutLifecycle(s3, bucket, wrapped);
        var want = S3Fidelity.BotoRules(wrapped);
        var stored = await Steady(ctx, () => StoredRules(s3, bucket), want, "the And-wrapped range rule");
        Ensure(Py.Equal(stored, want), $"the And-wrapped range must read back as written; read {Py.Repr(stored)}");

        var bare = Rule("range-bare", new LifecycleFilter { ObjectSizeGreaterThan = Low, ObjectSizeLessThan = High });
        var (code, message) = await S3Fidelity.ErrorPair(() => S3Fidelity.PutLifecycle(s3, bucket, bare), "the put was accepted but must be refused");
        Ensure(
            (code, message) == S3Fidelity.SchemaRefusal,
            $"two size bounds side by side in Filter answered {Py.Repr(code)} / {Py.Repr(message)}");

        var after = await Steady(ctx, () => StoredRules(s3, bucket), want, "the rules after the refusal");
        Ensure(Py.Equal(after, want), $"the refused put changed the stored rules to {Py.Repr(after)}");
    }

    private static LifecycleRule Rule(string id, LifecycleFilter filter) => new()
    {
        Id = id,
        Status = LifecycleRuleStatus.Enabled,
        Filter = filter,
        Expiration = new LifecycleRuleExpiration { Days = 7 },
    };

    /// <summary><c>_stored_rules</c>: the rules, or null for NoSuchLifecycleConfiguration.</summary>
    private static async Task<List<Dictionary<string, object?>>?> StoredRules(IAmazonS3 s3, string bucket)
    {
        var (rules, code) = await S3Fidelity.LifecycleRules(s3, bucket);
        return rules ?? (code == "NoSuchLifecycleConfiguration" ? null : throw Fail($"GetBucketLifecycleConfiguration raised {code}"));
    }

    /// <summary><c>_steady</c>: polls until <paramref name="read"/> equals <paramref name="want"/> on three reads in a row.</summary>
    private static async Task<T> Steady<T>(FidelityContext ctx, Func<Task<T>> read, object want, string what, int streak = 3)
    {
        var budget = Math.Min(SettleCapS, Math.Max(10.0, ctx.TimeLeftSeconds - 30.0));
        var clock = FidelityTime.StartNew();
        var hits = 0;
        while (true)
        {
            var last = await read();
            hits = Py.Equal(last, want) ? hits + 1 : 0;
            if (hits >= streak)
            {
                return last;
            }

            if (clock.Elapsed.TotalSeconds > budget)
            {
                throw Fail($"{what} never held for {streak} reads in {budget.ToString("0", CultureInfo.InvariantCulture)}s; last {Py.Repr(last)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }
}
