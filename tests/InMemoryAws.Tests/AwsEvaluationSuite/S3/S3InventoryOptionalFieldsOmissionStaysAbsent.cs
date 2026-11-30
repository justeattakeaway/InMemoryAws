// Translated from behavioral/s3/check_s3_inventory_optional_fields_omission_stays_absent.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-inventory-optional-fields-omission-stays-absent</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3InventoryOptionalFieldsOmissionStaysAbsent
{
    /// <summary>
    /// Members S3 will add to each inventory row on request. Order is asserted, not sorted:
    /// <c>OptionalFields</c> is a list and the service preserves the order it was given.
    /// </summary>
    private static readonly string[] Optional = ["Size", "LastModifiedDate", "StorageClass"];

    /// <summary>
    /// An inventory configuration sent without OptionalFields reads back without the key, while a
    /// sibling that declared OptionalFields reads them back as the same ordered list.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-inventory-optional-fields-omission-stays-absent")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var dest = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-inv-dst-");
        var src = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-inv-src-");
        var destArn = $"arn:aws:s3:::{dest}";
        await S3Fidelity.PutInventory(s3, src, S3Fidelity.Inventory("NoOptionalFields", destArn));
        await S3Fidelity.PutInventory(s3, src, S3Fidelity.Inventory("WithOptionalFields", destArn, optionalFields: Optional));
        var byId = await S3Fidelity.InventoryById(s3, src);
        var ids = byId.Keys.Order(StringComparer.Ordinal).ToList();
        Ensure(
            ids.SequenceEqual(["NoOptionalFields", "WithOptionalFields"]),
            $"the bucket must carry exactly the two configurations written; it reports {Py.Repr(ids)}");
        var bare = byId["NoOptionalFields"];
        Ensure(
            !bare.ContainsKey("OptionalFields"),
            "a configuration that declared no OptionalFields must not report the member at all; the " +
            $"document came back {Py.Repr(bare)}. `[]` and absent are different answers to 'which extra " +
            "columns will the report carry'");
        var declared = byId["WithOptionalFields"].GetValueOrDefault("OptionalFields");
        Ensure(
            Py.Equal(declared, Optional),
            $"OptionalFields must round-trip as the ordered list {Py.Repr(Optional)}; got {Py.Repr(declared)} — " +
            "without this the absence above is satisfied by an emulator that drops the member always");
    }
}
