// Translated from behavioral/s3/check_s3_inventory_get_rejected_for_an_unknown_configuration_id.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-inventory-get-rejected-for-an-unknown-configuration-id</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3InventoryGetRejectedForAnUnknownConfigurationId
{
    private static readonly (string?, string?) Missing = ("NoSuchConfiguration", "The specified configuration does not exist.");

    /// <summary>
    /// Reading an inventory configuration id that was never written is NoSuchConfiguration (404),
    /// not a 200 carrying an empty or default-filled document, with the effect absent (no listing
    /// entry) and a positive control proving the same operation resolves an id that does exist.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-inventory-get-rejected-for-an-unknown-configuration-id")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var dest = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-inv-dst-");
        var src = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-inv-src-");
        await S3Fidelity.PutInventory(s3, src, S3Fidelity.Inventory("Real", $"arn:aws:s3:::{dest}", filterPrefix: "inventory-data"));

        // The .NET SDK answers GetBucketInventoryConfiguration's 404 as an empty success; the refusal is read off the wire.
        var error = await S3Fidelity.InventoryGetError(ctx, src, "NeverWritten");
        var got = (error.Code, error.Message);
        Ensure(
            got == Missing,
            $"reading an inventory configuration id that does not exist must raise {Py.Repr(Missing)}; got " +
            $"{Py.Repr(got)}. A 200 with an empty document is the over-permissive shape that makes every " +
            "caller believe a configuration is in place");
        var ids = await S3Fidelity.InventoryIds(s3, src);
        Ensure(
            ids.SequenceEqual(["Real"]),
            "the effect must be absent: the failed read must not have created anything, so the bucket " +
            $"should still list exactly ['Real']; it lists {Py.Repr(ids)}");
        var control = S3Fidelity.Boto(await S3Fidelity.GetInventory(s3, src, "Real"));
        Ensure(
            Py.Equal(control.GetValueOrDefault("Filter"), new Dictionary<string, object?> { ["Prefix"] = "inventory-data" }),
            "the positive control must resolve the configuration that does exist, with its filter " +
            $"intact; got {Py.Repr(control)} — without it the rejection above is satisfied by an emulator whose " +
            "GetBucketInventoryConfiguration never succeeds for anything");
    }
}
