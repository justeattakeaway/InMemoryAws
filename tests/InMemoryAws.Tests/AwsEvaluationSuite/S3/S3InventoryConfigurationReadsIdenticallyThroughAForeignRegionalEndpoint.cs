// Translated from behavioral/s3/check_s3_inventory_configuration_reads_identically_through_a_foreign_regional_endpoint.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-inventory-configuration-reads-identically-through-a-foreign-regional-endpoint</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3InventoryConfigurationReadsIdenticallyThroughAForeignRegionalEndpoint
{
    /// <summary>
    /// An inventory configuration reads back identically through a client configured for ANOTHER region.
    /// The sub-resource is bucket-scoped, not client-region-scoped: a client whose SDK resolves the
    /// bucket into a foreign regional endpoint must still see the same document, not an empty read.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-inventory-configuration-reads-identically-through-a-foreign-regional-endpoint")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        // The foreign region is derived, never hardcoded: with a literal us-east-1 this check would be
        // vacuous whenever the account happens to be in us-east-1, and a vacuous check reads as coverage.
        var foreign = ctx.Region == "us-east-1" ? "us-west-2" : "us-east-1";
        Ensure(
            foreign != ctx.Region,
            "the foreign endpoint must differ from the bucket's region for this check to grade " +
            $"anything; both resolved to {Py.Repr(ctx.Region)}");
        var dest = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-inv-dst-");
        var src = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-inv-src-");
        await S3Fidelity.PutInventory(s3, src, S3Fidelity.Inventory("CrossRegion", $"arn:aws:s3:::{dest}", filterPrefix: "inventory-data"));
        var homeDoc = S3Fidelity.Boto(await S3Fidelity.GetInventory(s3, src, "CrossRegion"));
        Ensure(
            Py.Equal(homeDoc.GetValueOrDefault("Filter"), new Dictionary<string, object?> { ["Prefix"] = "inventory-data" }),
            "the home-region read must resolve the written configuration before the foreign read can be " +
            $"compared against it; got {Py.Repr(homeDoc)}");
        var other = ctx.S3Client(foreign);
        var foreignDoc = S3Fidelity.Boto(await S3Fidelity.GetInventory(other, src, "CrossRegion"));
        Ensure(
            Py.Equal(foreignDoc, homeDoc),
            $"the configuration read through the {Py.Repr(foreign)} endpoint must be the same document as the " +
            $"one read through {Py.Repr(ctx.Region)}; the foreign read returned {Py.Repr(foreignDoc)} against {Py.Repr(homeDoc)}");
        // And the bucket really is in the home region, so the read above genuinely crossed one.
        var located = (await other.GetBucketLocationAsync(new GetBucketLocationRequest { BucketName = src })).Location?.Value;
        Ensure(
            located == ctx.Region,
            $"GetBucketLocation through the {Py.Repr(foreign)} endpoint must still report the bucket's own " +
            $"region {Py.Repr(ctx.Region)}; it reported {Py.Repr(located)}");
    }
}
