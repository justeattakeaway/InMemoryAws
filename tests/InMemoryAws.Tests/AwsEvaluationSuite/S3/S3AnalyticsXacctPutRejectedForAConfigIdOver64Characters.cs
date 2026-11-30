// Translated from behavioral/s3/check_s3_analytics_xacct_put_rejected_for_a_config_id_over_64_characters.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-analytics-xacct-put-rejected-for-a-config-id-over-64-characters</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3AnalyticsXacctPutRejectedForAConfigIdOver64Characters
{
    /// <summary>The foreign account the export declares.</summary>
    private static readonly string Foreign = new('1', 12);

    /// <summary>The exact message S3 returns with the InvalidConfigId refusal.</summary>
    private const string InvalidIdMessage = "Config Id should not be more than 1 char and less than 64 chars in length";

    /// <summary>
    /// A 65-character configuration Id is refused InvalidConfigId with its exact message, while the
    /// 64-character boundary is accepted.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-analytics-xacct-put-rejected-for-a-config-id-over-64-characters")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-ana-");
        var dest = S3Fidelity.AnalyticsDestinationArn("len");
        var (over, limit) = (new string('a', 65), new string('b', 64));

        var error = await S3Fidelity.Error(
            () => S3Fidelity.PutAnalytics(s3, bucket, S3Fidelity.AnalyticsExport(over, dest, account: Foreign)),
            "the call SUCCEEDED where real AWS rejects it");
        Ensure(error.Code == "InvalidConfigId", $"a 65-character Id must be rejected InvalidConfigId; got {Py.Repr(error.Code)}");
        Ensure(
            error.Message == InvalidIdMessage,
            $"the InvalidConfigId refusal must carry the exact message {Py.Repr(InvalidIdMessage)}; got {Py.Repr(error.Message)}");
        var ids = await S3Fidelity.AnalyticsIds(s3, bucket);
        Ensure(ids.Count == 0, $"the rejected write must store nothing; the bucket lists {Py.Repr(ids)}");

        // Positive control at the boundary: exactly 64 characters is accepted.
        await S3Fidelity.PutAnalytics(s3, bucket, S3Fidelity.AnalyticsExport(limit, dest, account: Foreign));
        ids = await S3Fidelity.AnalyticsIds(s3, bucket);
        Ensure(ids.SequenceEqual([limit]), $"a 64-character Id is at the limit and must be listed; got {Py.Repr(ids.Select(i => i.Length).ToList())}");
    }
}
