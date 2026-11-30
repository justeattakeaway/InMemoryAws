// Translated from behavioral/s3/check_s3_inventory_put_replaces_rather_than_merges_the_configuration.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-inventory-put-replaces-rather-than-merges-the-configuration</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3InventoryPutReplacesRatherThanMergesTheConfiguration
{
    /// <summary>
    /// A replacing Put drops the members it omits, and List and Get agree on the result: neither
    /// route may keep serving a copy of the document the other has already moved past.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-inventory-put-replaces-rather-than-merges-the-configuration")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var dest = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", "true", "sim2real-scn-inv-dst-");
        var src = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", "true", "sim2real-scn-inv-src-");
        var destArn = $"arn:aws:s3:::{dest}";

        // The sibling: written once, never touched again, and read back through both routes at the end.
        await S3Fidelity.PutInventory(s3, src, S3Fidelity.Inventory("Sibling", destArn, filterPrefix: "sibling/"));

        await S3Fidelity.PutInventory(s3, src, S3Fidelity.Inventory("Subject", destArn, filterPrefix: "inventory-data", optionalFields: ["Size", "LastModifiedDate"]));
        var first = S3Fidelity.Boto(await S3Fidelity.GetInventory(s3, src, "Subject"));
        Ensure(
            Py.Equal(first.GetValueOrDefault("Filter"), S3Fidelity.Dict(("Prefix", "inventory-data")))
            && Py.Equal(first.GetValueOrDefault("OptionalFields"), new List<object?> { "Size", "LastModifiedDate" }),
            $"setup must land both optional members before they can be shown to disappear; the first write read back as {Py.Repr(first)}");

        // The second write drops Filter and OptionalFields and changes nothing else.
        await S3Fidelity.PutInventory(s3, src, S3Fidelity.Inventory("Subject", destArn));

        var listed = await S3Fidelity.InventoryById(s3, src);
        var listedIds = listed.Keys.Order(StringComparer.Ordinal).ToList();
        Ensure(
            listedIds.SequenceEqual(["Sibling", "Subject"]),
            $"the bucket must still carry exactly ['Sibling', 'Subject']; it reports {Py.Repr(listedIds)}");

        var subject = S3Fidelity.Boto(await S3Fidelity.GetInventory(s3, src, "Subject"));
        Ensure(
            Py.Equal(listed["Subject"], subject),
            $"List and Get must agree on the replaced document: the list entry reads {Py.Repr(listed["Subject"])} " +
            $"while Get reads {Py.Repr(subject)}. A replace that updates one route's store and not the other's " +
            "index leaves a caller who lists configurations seeing a filter the document no longer has");
        Ensure(
            !subject.ContainsKey("Filter") && !subject.ContainsKey("OptionalFields"),
            "a Put that omits Filter and OptionalFields must REPLACE the stored document, leaving " +
            $"neither behind; the configuration now reads {Py.Repr(subject)}. A merge means the caller cannot " +
            "ever widen a configuration back to the whole bucket");

        var sibling = S3Fidelity.Boto(await S3Fidelity.GetInventory(s3, src, "Sibling"));
        Ensure(
            Py.Equal(listed["Sibling"], sibling),
            "List and Get must agree on the untouched sibling too: the list entry reads " +
            $"{Py.Repr(listed["Sibling"])} while Get reads {Py.Repr(sibling)}");
        Ensure(
            Py.Equal(sibling.GetValueOrDefault("Filter"), S3Fidelity.Dict(("Prefix", "sibling/"))),
            "replacement must be scoped to the id written: the untouched sibling must keep its filter " +
            $"in both routes, but it now reads {Py.Repr(sibling)}");
    }
}
