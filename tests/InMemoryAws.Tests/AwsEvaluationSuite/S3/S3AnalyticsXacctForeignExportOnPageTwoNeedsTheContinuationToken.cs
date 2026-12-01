// Translated from behavioral/s3/check_s3_analytics_xacct_foreign_export_on_page_two_needs_the_continuation_token.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-analytics-xacct-foreign-export-on-page-two-needs-the-continuation-token</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3AnalyticsXacctForeignExportOnPageTwoNeedsTheContinuationToken
{
    /// <summary>The foreign account the export declares.</summary>
    private static readonly string Foreign = new('1', 12);

    /// <summary>
    /// A foreign export sorted 101st is absent from page one and found only by following the token.
    /// ListBucketAnalyticsConfigurations returns at most 100 documents per page and boto3 does not
    /// paginate it, so a single-call reader would miss the export.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-analytics-xacct-foreign-export-on-page-two-needs-the-continuation-token")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var owner = ctx.Account;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-ana-pg-");
        for (var i = 0; i < 100; i++)
        {
            await S3Fidelity.PutAnalytics(s3, bucket, S3Fidelity.AnalyticsWithoutExport($"cfg-{i:D3}"));
        }

        await S3Fidelity.PutAnalytics(s3, bucket, S3Fidelity.AnalyticsExport("zz-foreign", S3Fidelity.AnalyticsDestinationArn("pg"), account: Foreign));

        var first = await S3Fidelity.ListAnalyticsPage(s3, bucket);
        var page1 = first.AnalyticsConfigurationList ?? [];
        Ensure(page1.Count == 100, $"page one must hold exactly 100 documents; it holds {page1.Count}");
        Ensure(first.IsTruncated == true, $"page one of 101 configurations must be truncated; IsTruncated={Py.Repr(first.IsTruncated)}");
        Ensure(
            !string.IsNullOrEmpty(first.NextContinuationToken),
            $"a truncated page must carry a NextContinuationToken; the body keys are {Py.Repr(S3Fidelity.Boto(first).Keys.Order(StringComparer.Ordinal).ToList())}");
        Ensure(
            S3Fidelity.CrossAccount(page1, owner).Count == 0,
            $"page one must hold no cross-account export, so a single-call reader answers 'none'; it selected {Py.Repr(S3Fidelity.CrossAccount(page1, owner))}");

        var second = await S3Fidelity.ListAnalyticsPage(s3, bucket, first.NextContinuationToken);
        var page2 = second.AnalyticsConfigurationList ?? [];
        Ensure(second.IsTruncated == false, $"page two is the last page; IsTruncated={Py.Repr(second.IsTruncated)}");
        Ensure(
            S3Fidelity.CrossAccount(page2, owner).SequenceEqual([("zz-foreign", Foreign)]),
            $"the foreign export must be on page two and only there; page two selected {Py.Repr(S3Fidelity.CrossAccount(page2, owner))} " +
            $"from ids {Py.Repr(page2.Select(c => c.AnalyticsId).ToList())}");
        var ids = page1.Concat(page2).Select(c => c.AnalyticsId).ToList();
        Ensure(
            ids.Count == 101 && ids.Distinct(StringComparer.Ordinal).Count() == 101,
            $"the two pages together must hold all 101 configurations once each; they hold {ids.Count} entries, {ids.Distinct(StringComparer.Ordinal).Count()} distinct");
    }
}
