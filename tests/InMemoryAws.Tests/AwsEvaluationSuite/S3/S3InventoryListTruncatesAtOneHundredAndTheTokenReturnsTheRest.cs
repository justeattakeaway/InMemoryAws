// Translated from behavioral/s3/check_s3_inventory_list_truncates_at_one_hundred_and_the_token_returns_the_rest.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-inventory-list-truncates-at-one-hundred-and-the-token-returns-the-rest</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3InventoryListTruncatesAtOneHundredAndTheTokenReturnsTheRest
{
    /// <summary>
    /// One past the page size: ListBucketInventoryConfigurations takes no MaxResults, so 101
    /// configurations are the only way to reach the boundary.
    /// </summary>
    private const int N = 101;

    private const int Page = 100;

    /// <summary>
    /// ListBucketInventoryConfigurations pages at 100: the token returns exactly the remainder once,
    /// the second page echoes the token, and IsTruncated flips from true to false.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-inventory-list-truncates-at-one-hundred-and-the-token-returns-the-rest")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var dest = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-inv-dst-");
        var src = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-inv-src-");
        var destArn = $"arn:aws:s3:::{dest}";
        var want = Enumerable.Range(0, N).Select(i => $"cfg{i:D4}").ToList();
        foreach (var cfgId in want)
        {
            await S3Fidelity.PutInventory(s3, src, S3Fidelity.Inventory(cfgId, destArn));
        }

        var page1 = await S3Fidelity.ListInventoryPage(s3, src);
        var ids1 = (page1.InventoryConfigurationList ?? []).Select(c => c.InventoryId).ToList();
        Ensure(ids1.Count == Page, $"with {N} configurations written the first page must hold exactly {Page}; it held {ids1.Count}");
        Ensure(
            page1.IsTruncated == true,
            $"the first page must report IsTruncated=True; it reported {Py.Repr(page1.IsTruncated)} — an " +
            "emulator that returns everything on one page strands every token-following caller");
        var token = page1.NextToken;
        Ensure(!string.IsNullOrEmpty(token), $"a truncated page must carry a NextContinuationToken; got {Py.Repr(token)}");
        Ensure(
            page1.Token is null,
            "an unpaginated FIRST request must not echo a ContinuationToken it was never sent; the " +
            $"response carried {Py.Repr(page1.Token)}");
        var page2 = await S3Fidelity.ListInventoryPage(s3, src, token);
        var ids2 = (page2.InventoryConfigurationList ?? []).Select(c => c.InventoryId).ToList();
        Ensure(ids2.Count == N - Page, $"the second page must hold the remaining {N - Page}; it held {ids2.Count}: {Py.Repr(ids2)}");
        Ensure(page2.IsTruncated == false, $"the last page must report IsTruncated=False; it reported {Py.Repr(page2.IsTruncated)}");
        Ensure(
            page2.Token == token,
            $"the second page must echo the token it was sent; it echoed {Py.Repr(page2.Token)} for a request carrying {Py.Repr(token)}");
        Ensure(page2.NextToken is null, $"a final page must not offer another token; it offered {Py.Repr(page2.NextToken)}");
        var both = ids1.Concat(ids2).ToList();
        Ensure(
            both.Order(StringComparer.Ordinal).SequenceEqual(want),
            $"the two pages together must be exactly the {N} configurations written with no duplicate " +
            $"and no loss; they were {both.Count} ids, {both.Distinct(StringComparer.Ordinal).Count()} distinct");
    }
}
