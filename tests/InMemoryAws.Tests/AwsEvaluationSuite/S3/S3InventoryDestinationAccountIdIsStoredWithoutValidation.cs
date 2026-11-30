// Translated from behavioral/s3/check_s3_inventory_destination_account_id_is_stored_without_validation.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-inventory-destination-account-id-is-stored-without-validation</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3InventoryDestinationAccountIdIsStoredWithoutValidation
{
    /// <summary>
    /// PutBucketInventoryConfiguration's destination AccountId is an opaque string S3 never checks
    /// against the bucket's real owner: a short or non-numeric value round-trips unchanged.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-inventory-destination-account-id-is-stored-without-validation")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-inv-");
        var destArn = $"arn:aws:s3:::{bucket}";
        var values = new Dictionary<string, object?> { ["Short"] = "123", ["Letters"] = "abcdefghijkl", ["Dashed"] = "1111-2222-3333" };
        foreach (var (cfgId, account) in values)
        {
            await S3Fidelity.PutInventory(s3, bucket, S3Fidelity.Inventory(cfgId, destArn, filterPrefix: "inventory-data", accountId: (string)account!));
        }

        var byId = await S3Fidelity.InventoryById(s3, bucket);
        var got = values.Keys.ToDictionary(
            cfgId => cfgId,
            cfgId => S3Fidelity.Dig(byId[cfgId], "Destination", "S3BucketDestination").GetValueOrDefault("AccountId"),
            StringComparer.Ordinal);
        Ensure(
            Py.Equal(got, values),
            "every AccountId must be accepted and read back exactly as written — the member is an " +
            $"opaque string to S3, never checked against the bucket's real owner; wrote {Py.Repr(values)}, read {Py.Repr(got)}");
    }
}
