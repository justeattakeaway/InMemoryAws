// Translated from behavioral/s3/check_s3_inventory_get_per_id_matches_the_list_entry.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-inventory-get-per-id-matches-the-list-entry</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3InventoryGetPerIdMatchesTheListEntry
{
    /// <summary>
    /// GetBucketInventoryConfiguration for each Id returns exactly the document
    /// ListBucketInventoryConfigurations returns for that Id, across configurations with different optional
    /// members.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-inventory-get-per-id-matches-the-list-entry")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var dest = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-inv-dst-");
        var src = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-inv-src-");
        var destArn = $"arn:aws:s3:::{dest}";
        // Three configurations that differ in which OPTIONAL members they carry, so a per-Id read that
        // reconstructs a document from a template instead of returning what was stored diverges on at
        // least one of them.
        var shapes = new Dictionary<string, InventoryConfiguration>(StringComparer.Ordinal)
        {
            ["Bare"] = S3Fidelity.Inventory("Bare", destArn),
            ["Filtered"] = S3Fidelity.Inventory("Filtered", destArn, filterPrefix: "inventory-data"),
            ["Rich"] = S3Fidelity.Inventory("Rich", destArn, filterPrefix: "logs/", optionalFields: ["Size", "ETag"]),
        };
        foreach (var configuration in shapes.Values)
        {
            await S3Fidelity.PutInventory(s3, src, configuration);
        }

        var listed = await S3Fidelity.InventoryById(s3, src);
        var shapeIds = shapes.Keys.Order(StringComparer.Ordinal).ToList();
        var listedIds = listed.Keys.Order(StringComparer.Ordinal).ToList();
        // Cardinality BEFORE the loop: an empty mapping would make every comparison below vacuous.
        Ensure(listedIds.SequenceEqual(shapeIds), $"the list must report exactly {Py.Repr(shapeIds)}; it reported {Py.Repr(listedIds)}");
        var fetched = new Dictionary<string, Dictionary<string, object?>>(StringComparer.Ordinal);
        foreach (var cfgId in shapeIds)
        {
            fetched[cfgId] = S3Fidelity.Boto(await S3Fidelity.GetInventory(s3, src, cfgId));
        }

        var fetchedIds = fetched.Keys.Order(StringComparer.Ordinal).ToList();
        Ensure(
            fetchedIds.SequenceEqual(listedIds),
            $"N per-Id reads resolved {Py.Repr(fetchedIds)} while the single list call resolved {Py.Repr(listedIds)}");
        foreach (var cfgId in shapeIds)
        {
            Ensure(
                Py.Equal(fetched[cfgId], listed[cfgId]),
                $"the per-Id read of {Py.Repr(cfgId)} returned {Py.Repr(fetched[cfgId])} but the list entry for the " +
                $"same configuration is {Py.Repr(listed[cfgId])} — two routes to one document must agree, " +
                "including on which optional members are present");
        }
    }
}
