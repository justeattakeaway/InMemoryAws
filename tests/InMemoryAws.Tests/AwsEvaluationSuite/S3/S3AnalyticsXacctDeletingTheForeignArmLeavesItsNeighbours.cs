// Translated from behavioral/s3/check_s3_analytics_xacct_deleting_the_foreign_arm_leaves_its_neighbours.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-analytics-xacct-deleting-the-foreign-arm-leaves-its-neighbours</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3AnalyticsXacctDeletingTheForeignArmLeavesItsNeighbours
{
    /// <summary>The foreign account the export declares.</summary>
    private static readonly string Foreign = new('1', 12);

    /// <summary>
    /// DeleteBucketAnalyticsConfiguration removes only the addressed cross-account configuration:
    /// the two neighbouring configurations stay identical and the cross-account predicate then
    /// selects nothing.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-analytics-xacct-deleting-the-foreign-arm-leaves-its-neighbours")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var owner = ctx.Account;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-ana-");
        var dest = S3Fidelity.AnalyticsDestinationArn("del");
        AnalyticsConfiguration[] arms =
        [
            S3Fidelity.AnalyticsExport("Foreign", dest, account: Foreign),
            S3Fidelity.AnalyticsExport("Owner", dest, account: owner),
            S3Fidelity.AnalyticsWithoutExport("NoExport"),
        ];
        foreach (var cfg in arms)
        {
            await S3Fidelity.PutAnalytics(s3, bucket, cfg);
        }

        var before = await S3Fidelity.AnalyticsConfigs(s3, bucket);
        Ensure(
            S3Fidelity.CrossAccount(before, owner).SequenceEqual([("Foreign", Foreign)]),
            $"before the delete the predicate must select the foreign arm; got {Py.Repr(S3Fidelity.CrossAccount(before, owner))}");

        await s3.DeleteBucketAnalyticsConfigurationAsync(new DeleteBucketAnalyticsConfigurationRequest { BucketName = bucket, AnalyticsId = "Foreign" });
        var after = await S3Fidelity.AnalyticsConfigs(s3, bucket);
        var expected = arms[1..].Select(S3Fidelity.Boto).ToList();
        Ensure(
            Py.Equal(after.OrderBy(c => c.AnalyticsId, StringComparer.Ordinal).Select(S3Fidelity.Boto).ToList(), expected.OrderBy(c => (string)c["Id"]!, StringComparer.Ordinal).ToList()),
            "the delete must remove the foreign arm ONLY and leave both neighbours unchanged; expected " +
            $"{Py.Repr(expected)}, the bucket lists {Py.Repr(after.Select(S3Fidelity.Boto).ToList())}");
        Ensure(
            S3Fidelity.CrossAccount(after, owner).Count == 0,
            $"with the foreign arm gone the predicate must select nothing; it selected {Py.Repr(S3Fidelity.CrossAccount(after, owner))}");
    }
}
