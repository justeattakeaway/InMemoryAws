// Translated from behavioral/s3/check_s3_itc_put_rejected_when_the_document_id_differs_from_the_query_id.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-itc-put-rejected-when-the-document-id-differs-from-the-query-id</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3ItcPutRejectedWhenTheDocumentIdDiffersFromTheQueryId
{
    /// <summary>
    /// A document Id differing from the `id` query parameter is MalformedXML and stores nothing.
    /// Matching ids are then accepted and the document round-trips.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-itc-put-rejected-when-the-document-id-differs-from-the-query-id")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-itc-neg-");
        var control = S3Fidelity.Tiering("same", "Enabled", null, (90, "ARCHIVE_ACCESS"));
        await S3Fidelity.PutTieringControl(s3, bucket, control);
        var bad = S3Fidelity.Tiering("body-id", "Enabled", null, (90, "ARCHIVE_ACCESS"));
        var error = await S3Fidelity.Error(() => S3Fidelity.PutTiering(s3, bucket, bad, "query-id"), "the call succeeded; real AWS rejects it, so there is no error code");
        Ensure(
            (error.Code, error.Message) == ("MalformedXML", MalformedXmlMessage),
            "the refused document must be MalformedXML with the exact schema-validation message; " +
            $"got {Py.Repr((error.Code, error.Message))}");
        Ensure((int)error.StatusCode == 400, $"MalformedXML must carry HTTP 400; got {Py.Repr((int)error.StatusCode)}");
        foreach (var cid in new[] { "query-id", "body-id" })
        {
            // The .NET SDK answers GetBucketIntelligentTieringConfiguration's 404 as an empty success; the refusal is read off the wire.
            var gone = await S3Fidelity.TieringGetError(ctx, bucket, cid);
            Ensure(
                (gone.Code, gone.Message) == ("NoSuchConfiguration", NoSuchConfigurationMessage),
                $"neither Id may have been stored; Get {Py.Repr(cid)} answered {Py.Repr((gone.Code, gone.Message))}");
        }

        await S3Fidelity.EnsureTieringStoredNothing(s3, bucket, control.IntelligentTieringId);
    }

    /// <summary>The exact message real AWS returns for the refused mismatched Put.</summary>
    private const string MalformedXmlMessage = "The XML you provided was not well-formed or did not validate against our published schema";

    /// <summary>The exact message real AWS returns for a Get of an id that was never stored.</summary>
    private const string NoSuchConfigurationMessage = "The specified configuration does not exist.";
}
