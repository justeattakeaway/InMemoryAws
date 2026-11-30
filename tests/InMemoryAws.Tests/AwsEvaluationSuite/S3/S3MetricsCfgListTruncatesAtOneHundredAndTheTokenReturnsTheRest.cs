// Translated from behavioral/s3/check_s3_metrics_cfg_list_truncates_at_one_hundred_and_the_token_returns_the_rest.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-metrics-cfg-list-truncates-at-one-hundred-and-the-token-returns-the-rest</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3MetricsCfgListTruncatesAtOneHundredAndTheTokenReturnsTheRest
{
    /// <summary>
    /// The metrics list pages at 100 by Id order, not write order, and ContinuationToken returns
    /// exactly the lexicographically-remaining configurations, once, with IsTruncated flipping once.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-metrics-cfg-list-truncates-at-one-hundred-and-the-token-returns-the-rest")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-met-");
        var want = Enumerable.Range(0, N).Select(i => $"cfg{i:D4}").ToList();
        foreach (var cfgId in Enumerable.Reverse(want))
        {
            await S3Fidelity.PutMetrics(s3, bucket, S3Fidelity.Metrics(cfgId));
        }

        var sorted = want.Order(StringComparer.Ordinal).ToList();
        var page1 = S3Fidelity.Boto(await S3Fidelity.ListMetricsPage(s3, bucket));
        var ids1 = PageIds(page1);
        Ensure(
            ids1.SequenceEqual(sorted[..Page]),
            $"written last-to-first, the first page must still be the {Page} lexicographically " +
            $"smallest ids, not the last {Page} written; it held {Py.Repr(ids1)}");
        Ensure(
            Equals(page1.GetValueOrDefault("IsTruncated"), true),
            $"the first page must report IsTruncated=True; it reported {Py.Repr(page1.GetValueOrDefault("IsTruncated"))}");
        var token = page1.GetValueOrDefault("NextContinuationToken") as string;
        Ensure(!string.IsNullOrEmpty(token), $"a truncated page must carry a NextContinuationToken; got {Py.Repr(token)}");
        Ensure(
            !page1.ContainsKey("ContinuationToken"),
            "an unpaginated FIRST request must not echo a ContinuationToken it was never sent; the " +
            $"response carried {Py.Repr(page1.GetValueOrDefault("ContinuationToken"))}");
        var page2 = S3Fidelity.Boto(await S3Fidelity.ListMetricsPage(s3, bucket, token));
        var ids2 = PageIds(page2);
        Ensure(
            ids2.SequenceEqual(sorted[Page..]),
            "the second page must hold exactly the remaining lexicographically-largest " +
            $"{N - Page} ids, in order; it held {Py.Repr(ids2)}");
        Ensure(
            Equals(page2.GetValueOrDefault("IsTruncated"), false),
            $"the last page must report IsTruncated=False; it reported {Py.Repr(page2.GetValueOrDefault("IsTruncated"))}");
        Ensure(
            Equals(page2.GetValueOrDefault("ContinuationToken"), token),
            "the second page must echo the token it was sent; it echoed " +
            $"{Py.Repr(page2.GetValueOrDefault("ContinuationToken"))} for a request carrying {Py.Repr(token)}");
        Ensure(
            !page2.ContainsKey("NextContinuationToken"),
            "a final page must not offer another token; it offered " +
            $"{Py.Repr(page2.GetValueOrDefault("NextContinuationToken"))}");
    }

    /// <summary>
    /// One past the page size. ListBucketMetricsConfigurations takes no MaxResults, so the boundary is
    /// only reachable by writing 101 configurations.
    /// </summary>
    private const int N = 101;

    private const int Page = 100;

    /// <summary><c>[c["Id"] for c in page.get("MetricsConfigurationList") or []]</c>.</summary>
    private static List<string> PageIds(Dictionary<string, object?> page) =>
        [.. (page.GetValueOrDefault("MetricsConfigurationList") as List<object?> ?? []).Select(c => (string)((Dictionary<string, object?>)c!)["Id"]!)];
}
