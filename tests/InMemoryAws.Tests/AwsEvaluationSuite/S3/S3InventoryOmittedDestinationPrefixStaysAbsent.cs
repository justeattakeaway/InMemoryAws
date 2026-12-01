// Translated from behavioral/s3/check_s3_inventory_omitted_destination_prefix_stays_absent.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-inventory-omitted-destination-prefix-stays-absent</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3InventoryOmittedDestinationPrefixStaysAbsent
{
    /// <summary>
    /// A re-Put that omits Destination.S3BucketDestination.Prefix clears a previously set one.
    /// Replacement is scoped to the id written: an untouched sibling configuration keeps its own
    /// destination prefix throughout.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-inventory-omitted-destination-prefix-stays-absent")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var dest = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-inv-dst-");
        var src = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-inv-src-");
        var destArn = $"arn:aws:s3:::{dest}";
        await S3Fidelity.PutInventory(s3, src, S3Fidelity.Inventory("Sibling", destArn, filterPrefix: "inventory-data", destinationPrefix: "sibling-reports/"));
        await S3Fidelity.PutInventory(s3, src, S3Fidelity.Inventory("Subject", destArn, filterPrefix: "inventory-data", destinationPrefix: "subject-reports/"));
        var first = S3Fidelity.Dig(S3Fidelity.Boto(await S3Fidelity.GetInventory(s3, src, "Subject")), "Destination", "S3BucketDestination");
        Ensure(
            Equals(first.GetValueOrDefault("Prefix"), "subject-reports/"),
            "setup must land the destination prefix before it can be shown to disappear; the first " +
            $"write read back as {Py.Repr(first)}");
        await S3Fidelity.PutInventory(s3, src, S3Fidelity.Inventory("Subject", destArn, filterPrefix: "inventory-data"));
        var second = S3Fidelity.Dig(S3Fidelity.Boto(await S3Fidelity.GetInventory(s3, src, "Subject")), "Destination", "S3BucketDestination");
        Ensure(
            !second.ContainsKey("Prefix"),
            "a re-Put that omits the destination prefix must clear a previously set one, not retain " +
            $"it: the configuration now reads {Py.Repr(second)}. A merge means a caller can never widen an " +
            "inventory report back to its destination bucket's root");
        Ensure(
            Equals(second.GetValueOrDefault("Bucket"), destArn),
            $"the destination bucket ARN must still round-trip verbatim after the replacement; got {Py.Repr(second)}");
        var sibling = S3Fidelity.Dig(S3Fidelity.Boto(await S3Fidelity.GetInventory(s3, src, "Sibling")), "Destination", "S3BucketDestination");
        Ensure(
            Equals(sibling.GetValueOrDefault("Prefix"), "sibling-reports/"),
            "replacement must be scoped to the id written: the untouched sibling must keep its own " +
            $"destination prefix, but it now reads {Py.Repr(sibling)}");
    }
}
