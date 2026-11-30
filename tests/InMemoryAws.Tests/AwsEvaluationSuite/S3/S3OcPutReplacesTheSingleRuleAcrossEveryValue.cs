// Translated from behavioral/s3/check_s3_oc_put_replaces_the_single_rule_across_every_value.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-oc-put-replaces-the-single-rule-across-every-value</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3OcPutReplacesTheSingleRuleAcrossEveryValue
{
    /// <summary>
    /// Successive PutBucketOwnershipControls calls replace the one rule each time, never accumulate:
    /// after each of four writes, the read (polled past eventual consistency) shows only that value.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-oc-put-replaces-the-single-rule-across-every-value")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.NewBucket(ctx, "sim2real-oc-rep-", _ => { });
        string[] sequence = ["ObjectWriter", "BucketOwnerPreferred", "BucketOwnerEnforced", "ObjectWriter"];
        var observed = new List<List<string?>>();
        foreach (var value in sequence)
        {
            await S3Fidelity.PutOwnership(s3, bucket, value);
            observed.Add(await SettledRules(ctx, s3, bucket, value));
        }

        Ensure(observed.Count == sequence.Length, $"expected {sequence.Length} reads, got {Py.Repr(observed)}");
        Ensure(
            observed.Zip(sequence).All(p => p.First.SequenceEqual([p.Second])),
            $"each put must leave exactly the value it wrote; writes {Py.Repr(sequence)} read back {Py.Repr(observed)}");
    }

    /// <summary>
    /// <c>_settled_rules</c>: the rules once a read shows exactly [value], or the last read at the
    /// deadline. Bucket configuration is eventually consistent, so a read may still show the previous write.
    /// </summary>
    private static async Task<List<string?>> SettledRules(FidelityContext ctx, IAmazonS3 s3, string bucket, string value)
    {
        const double timeoutSeconds = 60.0;
        var budgetSeconds = Math.Max(1.0, Math.Min(timeoutSeconds, ctx.TimeLeftSeconds - 5.0));
        var clock = FidelityTime.StartNew();
        var stop = Math.Min(timeoutSeconds, budgetSeconds);
        while (true)
        {
            var rules = await S3Fidelity.OwnershipRules(s3, bucket);
            if (rules.SequenceEqual([value]))
            {
                return rules;
            }

            if (clock.Elapsed.TotalSeconds >= stop)
            {
                if (budgetSeconds < timeoutSeconds)
                {
                    throw new TimeoutException(
                        $"the check's time budget ran out after {clock.Elapsed.TotalSeconds:F1}s, before the {timeoutSeconds}s wait for " +
                        $"{Py.Repr(value)} ended (last read {Py.Repr(rules)}); not graded");
                }

                return rules;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
