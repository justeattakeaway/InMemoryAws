// Translated from behavioral/s3/check_s3_inventory_repeated_put_of_one_id_does_not_grow_the_list.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-inventory-repeated-put-of-one-id-does-not-grow-the-list</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3InventoryRepeatedPutOfOneIdDoesNotGrowTheList
{
    /// <summary>
    /// Re-putting one inventory configuration Id converges: the list keeps one entry per Id beside a
    /// sibling, and the stored document is identical each round and equal to what was written.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-inventory-repeated-put-of-one-id-does-not-grow-the-list")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var dest = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-inv-dst-");
        var src = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-inv-src-");
        var destArn = $"arn:aws:s3:::{dest}";
        var doc = S3Fidelity.Inventory("Repeated", destArn, filterPrefix: "inventory-data", optionalFields: ["Size"]);
        await S3Fidelity.PutInventory(s3, src, S3Fidelity.Inventory("Sibling", destArn, filterPrefix: "sibling/", optionalFields: ["Size"]));

        var seen = new List<Dictionary<string, object?>>();
        for (var round = 0; round < Rounds; round++)
        {
            await S3Fidelity.PutInventory(s3, src, doc);
            var byId = await S3Fidelity.InventoryById(s3, src);
            var ids = byId.Keys.Order(StringComparer.Ordinal).ToList();
            Ensure(
                ids.SequenceEqual(["Repeated", "Sibling"]),
                $"after a repeated put the bucket must still hold exactly ['Repeated', 'Sibling']; it " +
                $"holds {Py.Repr(ids)} — an implementation that appends instead of keying on the id " +
                "makes the enumeration's answer arbitrary");
            seen.Add(byId["Repeated"]);
        }

        Ensure(
            seen.Count == Rounds,
            $"the loop must have observed the configuration once per round; it observed {seen.Count}");
        Ensure(
            seen.All(read => Py.Equal(read, seen[0])),
            $"the stored document must be identical after every re-put; the {Rounds} reads were {Py.Repr(seen)}");
        Ensure(
            Py.Equal(seen[0].GetValueOrDefault("Filter"), S3Fidelity.Dict(("Prefix", "inventory-data"))),
            "convergence must be to the document that was written, not to an empty one; the converged " +
            $"read is {Py.Repr(seen[0])}");
    }

    private const int Rounds = 3;
}
