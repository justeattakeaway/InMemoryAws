// Translated from behavioral/s3/check_s3_analytics_xacct_put_rejected_past_one_thousand_configurations.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-analytics-xacct-put-rejected-past-one-thousand-configurations</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3AnalyticsXacctPutRejectedPastOneThousandConfigurations
{
    /// <summary>The foreign account the export declares.</summary>
    private static readonly string Foreign = new('1', 12);

    private const string LimitMessage = "You have attempted to create more configurations than the 1000 allowed.";

    /// <summary>
    /// The 1001st analytics configuration on a bucket is TooManyConfigurations; replacing one at the limit is not.
    /// A bucket holds at most 1000 analytics configurations, counted by distinct Id rather than by write:
    /// a new Id past the limit is refused, but a re-put of an existing Id at the limit still succeeds.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-analytics-xacct-put-rejected-past-one-thousand-configurations")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var owner = ctx.Account;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-ana-lim-");
        for (var i = 0; i < 1000; i++)
        {
            await S3Fidelity.PutAnalytics(s3, bucket, S3Fidelity.AnalyticsWithoutExport($"c{i:D4}"));
        }

        var error = await S3Fidelity.Error(
            () => S3Fidelity.PutAnalytics(s3, bucket, S3Fidelity.AnalyticsExport("c1000", S3Fidelity.AnalyticsDestinationArn("lim"), account: Foreign)),
            "the call SUCCEEDED where real AWS rejects it");
        Ensure(
            (error.Code, error.Message) == ("TooManyConfigurations", LimitMessage),
            "a NEW configuration Id past the 1000-per-bucket limit must be rejected with the " +
            $"1,000-configuration limit message; got {Py.Repr((error.Code, error.Message))}");
        var listed = await S3Fidelity.AnalyticsConfigs(s3, bucket);
        Ensure(
            listed.Count == 1000,
            $"the effect must be absent: the bucket must still hold exactly 1000 configurations; it holds {listed.Count}");
        Ensure(listed.All(c => c.AnalyticsId != "c1000"), "the rejected Id must not be listed");

        // Positive control: a re-put of an EXISTING Id at the limit is a replace and is accepted.
        await S3Fidelity.PutAnalytics(s3, bucket, S3Fidelity.AnalyticsExport("c0000", S3Fidelity.AnalyticsDestinationArn("lim"), account: Foreign));
        listed = await S3Fidelity.AnalyticsConfigs(s3, bucket);
        Ensure(listed.Count == 1000, $"a replace at the limit must not change the count; it is {listed.Count}");
        Ensure(
            S3Fidelity.CrossAccount(listed, owner).SequenceEqual([("c0000", Foreign)]),
            "the replaced configuration must now be the bucket's only cross-account export; the predicate " +
            $"selected {Py.Repr(S3Fidelity.CrossAccount(listed, owner))}");
    }
}
