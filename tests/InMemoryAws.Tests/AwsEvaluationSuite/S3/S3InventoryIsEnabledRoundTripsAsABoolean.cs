// Translated from behavioral/s3/check_s3_inventory_is_enabled_round_trips_as_a_boolean.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-inventory-is-enabled-round-trips-as-a-boolean</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3InventoryIsEnabledRoundTripsAsABoolean
{
    /// <summary>
    /// IsEnabled must deserialize to a real bool on both a True and a False configuration.
    /// `bool("false")` is True, so a target that leaves it as the serialized text would read a
    /// disabled configuration as enabled on exactly the state a single-configuration check cannot see.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-inventory-is-enabled-round-trips-as-a-boolean")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var dest = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-inv-dst-");
        var src = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-inv-src-");
        var destArn = $"arn:aws:s3:::{dest}";
        await S3Fidelity.PutInventory(s3, src, S3Fidelity.Inventory("Enabled", destArn, enabled: true));
        await S3Fidelity.PutInventory(s3, src, S3Fidelity.Inventory("Disabled", destArn, enabled: false));
        var byId = await S3Fidelity.InventoryById(s3, src);
        var ids = byId.Keys.Order(StringComparer.Ordinal).ToList();
        Ensure(ids.SequenceEqual(["Disabled", "Enabled"]), $"the bucket must carry exactly the two configurations written; it reports {Py.Repr(ids)}");
        var on = byId["Enabled"].GetValueOrDefault("IsEnabled");
        Ensure(
            on is true,
            $"IsEnabled must deserialize to the bool True, not {Py.Repr(on)} of type {Py.Repr(on?.GetType().Name)} — " +
            "the XML text 'true' is truthy and so hides the defect");
        var off = byId["Disabled"].GetValueOrDefault("IsEnabled");
        Ensure(
            off is false,
            $"IsEnabled must deserialize to the bool False, not {Py.Repr(off)} of type {Py.Repr(off?.GetType().Name)} — " +
            "the string 'false' is TRUTHY, so a disabled configuration would read as enabled");
        // The single-document read has to agree with the list, or the two paths disagree about the type.
        var solo = (await S3Fidelity.GetInventory(s3, src, "Disabled")).IsEnabled;
        Ensure(
            solo == false,
            $"GetBucketInventoryConfiguration reports IsEnabled={Py.Repr(solo)} for the disabled " +
            $"configuration while the list reports {Py.Repr(off)} — two code paths, one document");
    }
}
