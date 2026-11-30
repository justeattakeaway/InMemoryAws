// Translated from behavioral/s3/check_s3_inventory_absent_configuration_list_key_omitted.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-inventory-absent-configuration-list-key-omitted</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3InventoryAbsentConfigurationListKeyOmitted
{
    /// <summary>
    /// ListBucketInventoryConfigurations on an unconfigured bucket omits the list key entirely.
    /// A bucket with no configuration must OMIT `InventoryConfigurationList`, not return it empty,
    /// while a sibling bucket with one configuration must carry the member.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-inventory-absent-configuration-list-key-omitted")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bare = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-inv-bare-");
        var dest = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-inv-dst-");
        var configured = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-inv-src-");
        // The barrier FIRST: without a bucket that does return the key, "the key is absent" also passes
        // against an emulator whose ListBucketInventoryConfigurations returns nothing for anything.
        await S3Fidelity.PutInventory(s3, configured, S3Fidelity.Inventory("Present", $"arn:aws:s3:::{dest}"));
        var withCfg = await S3Fidelity.ListInventoryPage(s3, configured);
        var present = withCfg.InventoryConfigurationList;
        Ensure(
            present is not null && present.Select(c => c.InventoryId).SequenceEqual(["Present"]),
            "the configured bucket must report exactly one configuration named 'Present'; " +
            $"InventoryConfigurationList came back {Py.Repr(present?.Select(S3Fidelity.Boto).ToList())}");
        var body = S3Fidelity.Boto(await S3Fidelity.ListInventoryPage(s3, bare));
        Ensure(
            !body.ContainsKey("InventoryConfigurationList"),
            "an unconfigured bucket must OMIT InventoryConfigurationList, not return it empty; the " +
            $"response body was {Py.Repr(body)}. An emulator that returns [] here has changed the shape a " +
            "caller tests for absence with");
        Ensure(
            Equals(body.GetValueOrDefault("IsTruncated"), false),
            $"the unconfigured response must still carry IsTruncated=False; body was {Py.Repr(body)}");
    }
}
