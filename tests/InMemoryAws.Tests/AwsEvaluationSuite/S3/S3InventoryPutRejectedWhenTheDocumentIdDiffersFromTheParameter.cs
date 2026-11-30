// Translated from behavioral/s3/check_s3_inventory_put_rejected_when_the_document_id_differs_from_the_parameter.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-inventory-put-rejected-when-the-document-id-differs-from-the-parameter</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3InventoryPutRejectedWhenTheDocumentIdDiffersFromTheParameter
{
    /// <summary>
    /// A document Id that differs from the ?id= parameter is rejected IdMismatch with S3's own
    /// message, not the metrics-configuration sibling's generic MalformedXML, and nothing is stored.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-inventory-put-rejected-when-the-document-id-differs-from-the-parameter")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var dest = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-inv-dst-");
        var src = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-inv-src-");
        var doc = S3Fidelity.Inventory("DocumentId", $"arn:aws:s3:::{dest}");
        // Break exactly one thing: the parameter id, while the document stays valid on its own.
        var error = await S3Fidelity.Error(
            () => S3Fidelity.PutInventory(s3, src, doc, id: "ParameterId"),
            "the call succeeded where real AWS rejects it");
        Ensure(
            error.Code == "IdMismatch",
            $"a document id that differs from the ?id= parameter must be rejected IdMismatch; got {Py.Repr(error.Code)}. " +
            "Accepting it stores the configuration under an id the caller cannot predict");
        Ensure(
            error.Message == "Document ID does not match the specified configuration ID.",
            $"IdMismatch must carry S3's own message; got {Py.Repr(error.Message)}");
        var ids = await S3Fidelity.InventoryIds(s3, src);
        Ensure(
            ids.Count == 0,
            "the effect must be absent: the rejected put must have stored nothing under either id, so " +
            $"the bucket should list no configurations; it lists {Py.Repr(ids)}");
        // Positive control in the same file: the same document with matching ids is accepted.
        await S3Fidelity.PutInventory(s3, src, doc);
        ids = await S3Fidelity.InventoryIds(s3, src);
        Ensure(
            ids.SequenceEqual(["DocumentId"]),
            $"the control put with matching ids must store exactly ['DocumentId']; the bucket lists {Py.Repr(ids)} " +
            "— without this control the rejection above is satisfied by an emulator whose put never succeeds");
    }
}
