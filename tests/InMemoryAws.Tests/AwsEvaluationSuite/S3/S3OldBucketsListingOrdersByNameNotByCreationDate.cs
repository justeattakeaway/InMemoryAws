// Translated from behavioral/s3/check_s3_old_buckets_listing_orders_by_name_not_by_creation_date.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.S3OldBucketsEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-old-buckets-listing-orders-by-name-not-by-creation-date</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3OldBucketsListingOrdersByNameNotByCreationDate
{
    /// <summary>
    /// Buckets created in the order z, a, m list as a, m, z — by name — while their CreationDates keep
    /// the creation order z &lt;= a &lt;= m; a caller assuming date order over the listing gets the wrong count.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-old-buckets-listing-orders-by-name-not-by-creation-date")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var east = ctx.S3Client("us-east-1");
        var tok = FidelityContext.UniqueName("sim2real-scn-oldb-ord-");
        var region = Regional(ctx);
        foreach (var suffix in new[] { "z", "a", "m" })
        {
            await NewBucket(ctx, $"{tok}-{suffix}", region, exact: true);
        }

        var entries = await Poll(() => ListAll(east, tok), e => e.Count == 3, timeoutS: 60.0, description: "the three buckets list");
        var order = entries.Select(b => b.BucketName[(b.BucketName.LastIndexOf('-') + 1)..]).ToList();
        Ensure(order.SequenceEqual(["a", "m", "z"]), $"ListBuckets must order by name; got {Py.Repr(order)}");
        var by = entries.ToDictionary(b => b.BucketName[(b.BucketName.LastIndexOf('-') + 1)..], b => S3Fidelity.Utc(b.CreationDate), StringComparer.Ordinal);
        Ensure(
            by["z"] <= by["a"] && by["a"] <= by["m"],
            $"CreationDate must keep the creation order z <= a <= m; got {Py.Repr(by.ToDictionary(e => e.Key, e => Iso(e.Value)))}");
    }
}
