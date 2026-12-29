// Translated from behavioral/s3/check_lifecycle_expiration_empty_days_element_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text;
using Amazon.Runtime.Internal;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.lifecycle-expiration-empty-days-element-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class LifecycleExpirationEmptyDaysElementRejected
{
    private const string Check = "lifecycle-expiration-empty-days-element-rejected";
    private const int Days = 30;
    private const string WithDays = "<Expiration><Days>30</Days></Expiration>";
    private const string WithoutDays = "<Expiration><Days></Days></Expiration>";
    private static readonly (string? Code, string? Message) RefusedDays = ("InvalidArgument", "'Days' for Expiration action must be a positive integer");

    /// <summary>
    /// <c>blank_days</c>: Days serialises only as an integer, so it is emptied before signing and the body
    /// checksum header the SDK computed is recomputed over the edited body.
    /// </summary>
    private static void BlankDays(IRequest request)
    {
        var body = Encoding.UTF8.GetString(S3Fidelity.RequestBody(request));
        Ensure(body.Split(WithDays).Length == 2, $"the serialised body has no single {Py.Repr(WithDays)}: {body}");
        var sums = request.Headers.Keys.Where(h => h.StartsWith("x-amz-checksum-", StringComparison.OrdinalIgnoreCase)).ToList();
        Ensure(
            sums is [var sum] && sum.Equals("x-amz-checksum-crc32", StringComparison.OrdinalIgnoreCase),
            $"the SDK sent body checksum headers {Py.Repr(sums)}, expected only CRC32");
        S3Fidelity.ReplaceInRequestBody(request, WithDays, WithoutDays);
    }

    /// <summary><c>_rules_once_visible</c>: the bucket's lifecycle rules, read until the rule <paramref name="ruleId"/> is visible.</summary>
    private static async Task<List<Dictionary<string, object?>>> RulesOnceVisible(FidelityContext ctx, IAmazonS3 s3, string bucket, string ruleId)
    {
        var budget = Math.Max(5.0, Math.Min(60.0, ctx.TimeLeftSeconds - 60.0));
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var (rules, code) = await S3Fidelity.LifecycleRules(s3, bucket);
            Ensure(rules is not null || code == "NoSuchLifecycleConfiguration", $"GetBucketLifecycleConfiguration was refused with {Py.Repr(code)}");
            rules ??= [];
            if (rules.Select(r => (string?)r["ID"]).SequenceEqual([ruleId]))
            {
                return rules;
            }

            Ensure(clock.Elapsed.TotalSeconds <= budget, $"the accepted lifecycle rule never read back; last read {Py.Repr(rules)}");
            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }

    /// <summary>
    /// PutBucketLifecycleConfiguration refuses an Expiration whose Days element is empty, storing no
    /// configuration on a fresh bucket and keeping a stored rule; the same rule with Days is accepted.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_LifecycleExpiration.html
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/intro-lifecycle-rules.html
    /// </summary>
    [Test]
    [DisplayName("s3.lifecycle-expiration-empty-days-element-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var hook = new S3OperationHook<PutLifecycleConfigurationRequest>(ctx);
        var s3 = hook.Client;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-lced-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        Task<PutLifecycleConfigurationResponse> PutLifecycle() => S3Fidelity.PutLifecycle(s3, bucket, new LifecycleRule
        {
            Id = "expire-scratch",
            Status = LifecycleRuleStatus.Enabled,
            Filter = new LifecycleFilter { Prefix = "scratch/" },
            Expiration = new LifecycleRuleExpiration { Days = Days },
        });
        Task<(string? Code, string? Message)> PutBlankDays() =>
            S3Fidelity.ClientError(() => hook.During(BlankDays, PutLifecycle), "the call was accepted but should be refused");

        var got = await PutBlankDays();
        Ensure(got == RefusedDays, $"an Expiration with an empty Days element answered {S3Fidelity.Repr(got)}");
        var noneStored = await S3Fidelity.LifecycleRefusal(ctx, bucket);
        Ensure(noneStored == S3Fidelity.NoLifecycle, $"after the refused put the lifecycle read answered {S3Fidelity.Repr(noneStored)}");

        await PutLifecycle();
        var stored = await RulesOnceVisible(ctx, s3, bucket, "expire-scratch");
        var expiration = stored[0].GetValueOrDefault("Expiration");
        Ensure(Py.Equal(expiration, S3Fidelity.Dict(("Days", Days))), $"the accepted rule reads back with Expiration {Py.Repr(expiration)}");

        got = await PutBlankDays();
        Ensure(got == RefusedDays, $"an empty Days element over a stored rule answered {S3Fidelity.Repr(got)}");
        var kept = await S3Fidelity.StoredLifecycleRules(s3, bucket);
        Ensure(Py.Equal(kept, stored), $"the refused put changed the stored rules from {Py.Repr(stored)} to {Py.Repr(kept)}");
    }
}
