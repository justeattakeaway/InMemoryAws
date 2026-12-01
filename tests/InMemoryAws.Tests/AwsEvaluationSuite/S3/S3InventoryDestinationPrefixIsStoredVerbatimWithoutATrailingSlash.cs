// Translated from behavioral/s3/check_s3_inventory_destination_prefix_is_stored_verbatim_without_a_trailing_slash.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-inventory-destination-prefix-is-stored-verbatim-without-a-trailing-slash</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3InventoryDestinationPrefixIsStoredVerbatimWithoutATrailingSlash
{
    /// <summary>Destination prefixes that differ only by a trailing slash or a nested segment.</summary>
    private static readonly Dictionary<string, object?> Prefixes = new(StringComparer.Ordinal)
    {
        ["Bare"] = "reports",
        ["Slashed"] = "reports/",
        ["Nested"] = "reports/daily",
    };

    /// <summary>
    /// A destination Prefix reads back exactly as written: "reports" gains no slash and "reports/" keeps it.
    /// Selecting configurations by destination prefix compares these strings, so Get and List must both
    /// return each one verbatim and keep the three configurations distinct.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-inventory-destination-prefix-is-stored-verbatim-without-a-trailing-slash")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var destArn = $"arn:aws:s3:::{await S3Fidelity.CreateBucket(ctx, "sim2real-scn-inv-dst-")}";
        var src = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-inv-src-");
        foreach (var (cfgId, prefix) in Prefixes)
        {
            await S3Fidelity.PutInventory(s3, src, S3Fidelity.Inventory(cfgId, destArn, destinationPrefix: (string)prefix!));
        }

        var got = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var cfgId in Prefixes.Keys)
        {
            got[cfgId] = (await S3Fidelity.GetInventory(s3, src, cfgId)).Destination?.S3BucketDestination?.Prefix;
        }

        Ensure(Py.Equal(got, Prefixes), $"GetBucketInventoryConfiguration must return each Prefix verbatim {Py.Repr(Prefixes)}; got {Py.Repr(got)}");
        var listed = ((await S3Fidelity.ListInventoryPage(s3, src)).InventoryConfigurationList ?? [])
            .ToDictionary(c => c.InventoryId, c => (object?)c.Destination?.S3BucketDestination?.Prefix, StringComparer.Ordinal);
        Ensure(
            Py.Equal(listed, Prefixes),
            "ListBucketInventoryConfigurations must list the three configurations with their prefixes " +
            $"verbatim {Py.Repr(Prefixes)}; got {Py.Repr(listed)}");
        var ids = await S3Fidelity.InventoryIds(s3, src);
        Ensure(
            ids.SequenceEqual(Prefixes.Keys.Order(StringComparer.Ordinal)),
            $"three Ids were written, so three must be listed; got {Py.Repr(ids)}");
    }
}
