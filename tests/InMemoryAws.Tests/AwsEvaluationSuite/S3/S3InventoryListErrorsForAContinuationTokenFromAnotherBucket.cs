// Translated from behavioral/s3/check_s3_inventory_list_errors_for_a_continuation_token_from_another_bucket.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-inventory-list-errors-for-a-continuation-token-from-another-bucket</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3InventoryListErrorsForAContinuationTokenFromAnotherBucket
{
    private const int N = 101;

    private const int Page = 100;

    private static readonly (string?, string?) CrossBucketTokenError = ("InternalError", "We encountered an internal error. Please try again.");

    /// <summary>
    /// A continuation token minted for one bucket's inventory list errors on a different bucket
    /// instead of being treated as that bucket's own first page or resolved against its contents.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-inventory-list-errors-for-a-continuation-token-from-another-bucket")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var dest = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-inv-dst-");
        var src = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-inv-src-");
        var other = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-inv-oth-");
        var destArn = $"arn:aws:s3:::{dest}";
        for (var i = 0; i < N; i++)
        {
            await S3Fidelity.PutInventory(s3, src, S3Fidelity.Inventory($"cfg{i:D4}", destArn));
        }

        await S3Fidelity.PutInventory(s3, other, S3Fidelity.Inventory("own", destArn));
        var page1 = await S3Fidelity.ListInventoryPage(s3, src);
        var token = page1.NextToken;
        Ensure(
            !string.IsNullOrEmpty(token),
            "setup needs a truncated first page to take a real token from; the page reported " +
            $"IsTruncated={Py.Repr(page1.IsTruncated)} and NextContinuationToken={Py.Repr(token)}");
        // Break exactly one thing: replay src's real token against a bucket that never issued it.
        var error = await S3Fidelity.Error(
            () => S3Fidelity.ListInventoryPage(s3, other, token),
            "the call succeeded; real AWS rejects it, so there is no error code");
        var got = (error.Code, error.Message);
        Ensure(
            got == CrossBucketTokenError,
            $"a token real S3 minted for another bucket must error {Py.Repr(CrossBucketTokenError)}, not " +
            $"be silently treated as {Py.Repr(other)}'s own first page or resolved against its contents; got " +
            $"{Py.Repr(got)}. An emulator that validates only the token's shape, ignoring which " +
            "bucket minted it, turns this into either a clean 200 or a MalformedContinuationToken " +
            "that real S3 does not give here");
        // Positive control, in this file: the same token still resolves the remainder on the bucket
        // it was actually issued for, so the rejection above is about the bucket, not the token itself.
        var page2 = await S3Fidelity.ListInventoryPage(s3, src, token);
        var ids2 = (page2.InventoryConfigurationList ?? []).Select(c => c.InventoryId).ToList();
        Ensure(
            ids2.Count == N - Page,
            $"the token must still resolve the remaining {N - Page} configurations on its own bucket; it returned {ids2.Count}: {Py.Repr(ids2)}");
    }
}
