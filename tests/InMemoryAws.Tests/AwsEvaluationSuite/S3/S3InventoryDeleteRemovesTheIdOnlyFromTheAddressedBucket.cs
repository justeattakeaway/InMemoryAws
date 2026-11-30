// Translated from behavioral/s3/check_s3_inventory_delete_removes_the_id_only_from_the_addressed_bucket.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-inventory-delete-removes-the-id-only-from-the-addressed-bucket</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3InventoryDeleteRemovesTheIdOnlyFromTheAddressedBucket
{
    private const string Id = "Shared";

    private static readonly (string?, string?) Missing = ("NoSuchConfiguration", "The specified configuration does not exist.");

    /// <summary>
    /// Inventory Ids are scoped per bucket: deleting "Shared" on one bucket leaves the same Id on another intact.
    /// After the delete the addressed bucket answers NoSuchConfiguration while the sibling still returns its
    /// own document, until it is deleted too.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-inventory-delete-removes-the-id-only-from-the-addressed-bucket")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var destArn = $"arn:aws:s3:::{await S3Fidelity.CreateBucket(ctx, "sim2real-scn-inv-dst-")}";
        var docs = new List<(string Bucket, Dictionary<string, object?> Doc)>();
        foreach (var label in new[] { "a", "b" })
        {
            var src = await S3Fidelity.CreateBucket(ctx, $"sim2real-scn-inv-{label}-");
            var configuration = S3Fidelity.Inventory(Id, destArn, filterPrefix: $"{label}/", destinationPrefix: label);
            docs.Add((src, S3Fidelity.Boto(configuration)));
            await S3Fidelity.PutInventory(s3, src, configuration);
        }

        var (first, second) = (docs[0].Bucket, docs[1].Bucket);
        await s3.DeleteBucketInventoryConfigurationAsync(new DeleteBucketInventoryConfigurationRequest { BucketName = first, InventoryId = Id });
        // The .NET SDK answers GetBucketInventoryConfiguration's 404 as an empty success; the refusal is read off the wire.
        var error = await S3Fidelity.InventoryGetError(ctx, first, Id);
        var got = (error.Code, error.Message);
        Ensure(got == Missing, $"the addressed bucket must no longer hold {Py.Repr(Id)}; Get answered {Py.Repr(got)}");
        var firstIds = await S3Fidelity.InventoryIds(s3, first);
        Ensure(firstIds.Count == 0, $"the addressed bucket must list nothing after the delete; got {Py.Repr(firstIds)}");
        var kept = S3Fidelity.Boto(await S3Fidelity.GetInventory(s3, second, Id));
        Ensure(
            Py.Equal(kept, docs[1].Doc),
            $"the other bucket's {Py.Repr(Id)} must survive with its own document {Py.Repr(docs[1].Doc)}; got {Py.Repr(kept)}");
        await s3.DeleteBucketInventoryConfigurationAsync(new DeleteBucketInventoryConfigurationRequest { BucketName = second, InventoryId = Id });
        error = await S3Fidelity.InventoryGetError(ctx, second, Id);
        got = (error.Code, error.Message);
        Ensure(got == Missing, $"deleting it on the second bucket must remove it there too; Get answered {Py.Repr(got)}");
    }
}
