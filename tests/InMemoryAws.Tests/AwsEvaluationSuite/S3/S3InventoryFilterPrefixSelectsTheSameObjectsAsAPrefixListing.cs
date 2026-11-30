// Translated from behavioral/s3/check_s3_inventory_filter_prefix_selects_the_same_objects_as_a_prefix_listing.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-inventory-filter-prefix-selects-the-same-objects-as-a-prefix-listing</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3InventoryFilterPrefixSelectsTheSameObjectsAsAPrefixListing
{
    /// <summary>No trailing slash, so a key that merely continues the prefix's characters is still in scope.</summary>
    private const string FilterPrefix = "inventory-data";

    /// <summary>
    /// "inventory-datastore-note.txt" is in scope because a prefix is a byte prefix; an implementation
    /// that treats it as a path segment diverges only on that key.
    /// </summary>
    private static readonly string[] Inside = ["inventory-data/2026/part-0.csv", "inventory-datastore-note.txt"];

    private static readonly string[] Outside = ["inventory/2026/part-0.csv", "logs/other.txt"];

    /// <summary>
    /// An inventory configuration's Filter.Prefix round-trips and selects exactly the keys a
    /// ListObjectsV2 prefix listing returns, treating the prefix as bytes rather than a path segment.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/storage-inventory.html
    /// </summary>
    [Test]
    [DisplayName("s3.s3-inventory-filter-prefix-selects-the-same-objects-as-a-prefix-listing")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var dest = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-inv-dst-");
        var src = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-inv-src-");
        foreach (var key in Inside.Concat(Outside))
        {
            await s3.PutObjectAsync(new PutObjectRequest { BucketName = src, Key = key, ContentBody = key });
        }

        await S3Fidelity.PutInventory(s3, src, S3Fidelity.Inventory("SourceScoped", $"arn:aws:s3:::{dest}", filterPrefix: FilterPrefix));

        // Cardinality of the seed FIRST: a selection assertion over an empty bucket grades nothing.
        var everything = await Keys(s3, src);
        var all = Inside.Concat(Outside).Order(StringComparer.Ordinal).ToList();
        Ensure(
            everything.SequenceEqual(all),
            "the seed must be readable in full before the predicate can be graded; the bucket lists " +
            $"{Py.Repr(everything)}, expected {Py.Repr(all)}");
        var declared = ((await S3Fidelity.GetInventory(s3, src, "SourceScoped")).InventoryFilter?.InventoryFilterPredicate as InventoryPrefixPredicate)?.Prefix;
        Ensure(
            declared == FilterPrefix,
            "the configuration's source prefix must round-trip verbatim before it can be used as the " +
            $"predicate under test; got {Py.Repr(declared)}");
        var selected = await Keys(s3, src, declared);
        var inside = Inside.Order(StringComparer.Ordinal).ToList();
        Ensure(
            selected.SequenceEqual(inside),
            $"the object set the declared source prefix {Py.Repr(declared)} selects must be exactly " +
            $"{Py.Repr(inside)}; ListObjectsV2 returned {Py.Repr(selected)}. The near-miss key " +
            "'inventory-datastore-note.txt' is INSIDE the scope because a prefix is a byte prefix, not " +
            "a path segment");
        foreach (var key in Outside)
        {
            Ensure(
                !selected.Contains(key),
                $"{Py.Repr(key)} must be excluded by the source prefix {Py.Repr(declared)} while remaining present in " +
                $"the bucket; the selection was {Py.Repr(selected)}");
            await s3.GetObjectMetadataAsync(src, key); // still there — excluded, not deleted
        }
    }

    /// <summary><c>_keys(s3, bucket, prefix)</c>: every key, sorted, paginated.</summary>
    private static async Task<List<string>> Keys(IAmazonS3 s3, string bucket, string? prefix = null)
    {
        var keys = new List<string>();
        var request = new ListObjectsV2Request { BucketName = bucket, Prefix = prefix };
        await foreach (var page in s3.Paginators.ListObjectsV2(request).Responses)
        {
            keys.AddRange((page.S3Objects ?? []).Select(o => o.Key));
        }

        return [.. keys.Order(StringComparer.Ordinal)];
    }
}
