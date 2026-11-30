// Translated from behavioral/s3/check_s3_inventory_source_filter_prefix_is_not_the_destination_prefix.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-inventory-source-filter-prefix-is-not-the-destination-prefix</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3InventorySourceFilterPrefixIsNotTheDestinationPrefix
{
    /// <summary>
    /// Filter.Prefix and Destination.Prefix are independent members that never substitute for each other.
    ///
    /// Two configurations on one bucket set the two members in opposite directions, so an
    /// implementation that conflates them fails on one of the pair whichever way it conflates.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-inventory-source-filter-prefix-is-not-the-destination-prefix")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var dest = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", "true", "sim2real-scn-inv-dst-");
        var src = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", "true", "sim2real-scn-inv-src-");
        var destArn = $"arn:aws:s3:::{dest}";

        // Arm 1: source filter set, destination prefix omitted.
        await S3Fidelity.PutInventory(s3, src, S3Fidelity.Inventory("SourceSideOnly", destArn, filterPrefix: "inventory-data"));
        // Arm 2: the mirror image — destination prefix set, no source filter at all.
        await S3Fidelity.PutInventory(s3, src, S3Fidelity.Inventory("DestSideOnly", destArn, destinationPrefix: "delivered/"));

        var byId = await S3Fidelity.InventoryById(s3, src);
        var ids = byId.Keys.Order(StringComparer.Ordinal).ToList();
        Ensure(
            ids.SequenceEqual(["DestSideOnly", "SourceSideOnly"]),
            $"the bucket must carry exactly the two configurations written; it reports {Py.Repr(ids)}");

        var sourceSide = byId["SourceSideOnly"];
        Ensure(
            Py.Equal(sourceSide.GetValueOrDefault("Filter"), S3Fidelity.Dict(("Prefix", "inventory-data"))),
            "the source-side filter must round-trip as exactly {'Prefix': 'inventory-data'}; got " +
            Py.Repr(sourceSide.GetValueOrDefault("Filter")));
        var sourceDestination = S3Fidelity.Dig(sourceSide, "Destination", "S3BucketDestination");
        Ensure(
            !sourceDestination.ContainsKey("Prefix"),
            "a source-side Filter.Prefix must not appear as a DESTINATION prefix; the destination came " +
            $"back {Py.Repr(sourceDestination)}");

        var destSide = byId["DestSideOnly"];
        Ensure(
            !destSide.ContainsKey("Filter"),
            "a configuration written with no Filter must not grow one from its destination prefix; the " +
            $"document came back {Py.Repr(destSide)}. An emulator that synthesises Filter here silently " +
            "narrows which objects the report would cover");
        var destDestination = S3Fidelity.Dig(destSide, "Destination", "S3BucketDestination");
        Ensure(
            Equals(destDestination.GetValueOrDefault("Prefix"), "delivered/"),
            $"the destination-side prefix must round-trip as 'delivered/'; got {Py.Repr(destDestination)}");
    }
}
