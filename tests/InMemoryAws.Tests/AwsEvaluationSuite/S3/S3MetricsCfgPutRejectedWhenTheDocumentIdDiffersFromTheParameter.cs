// Translated from behavioral/s3/check_s3_metrics_cfg_put_rejected_when_the_document_id_differs_from_the_parameter.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-metrics-cfg-put-rejected-when-the-document-id-differs-from-the-parameter</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3MetricsCfgPutRejectedWhenTheDocumentIdDiffersFromTheParameter
{
    /// <summary>
    /// A metrics ?id= / <Id> mismatch is MalformedXML (inventory: IdMismatch) and stores nothing.
    /// Matching ids are then accepted and the document round-trips.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-metrics-cfg-put-rejected-when-the-document-id-differs-from-the-parameter")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-met-");
        var doc = S3Fidelity.Metrics("DocumentId", S3Fidelity.MetricsTag("priority", "high"));
        // Break exactly one thing: the parameter id. The document alone is valid.
        var error = await S3Fidelity.Error(
            () => S3Fidelity.PutMetrics(s3, bucket, doc, "ParameterId"),
            "the call succeeded; real AWS rejects it, so there is no error to read");
        Ensure(
            error.Code == "MalformedXML",
            "a metrics document id differing from the ?id= parameter must be rejected MalformedXML — the " +
            "inventory API answers the same mistake with IdMismatch, so a shared validator cannot serve " +
            $"both; got {Py.Repr(error.Code)}");
        Ensure(
            error.Message == MalformedXmlMessage,
            $"the MalformedXML refusal must carry the exact message {Py.Repr(MalformedXmlMessage)}; " +
            $"got {Py.Repr(error.Message)}");
        var ids = await S3Fidelity.MetricsIds(s3, bucket);
        Ensure(
            ids.Count == 0,
            "the effect must be absent: the rejected put must have stored nothing under either id, so " +
            $"the bucket should list no configurations; it lists {Py.Repr(ids)}");
        // Positive control in the same file: matching ids are accepted and the document round-trips.
        await S3Fidelity.PutMetrics(s3, bucket, doc);
        var stored = await S3Fidelity.GetMetrics(s3, bucket, "DocumentId");
        var want = S3Fidelity.Boto(doc);
        Ensure(
            Py.Equal(stored, want),
            $"the control put with matching ids must be accepted and round-trip as {Py.Repr(want)}; got " +
            $"{Py.Repr(stored)} — without it the rejection above is satisfied by an emulator whose put never " +
            "succeeds");
    }

    /// <summary>The exact message real AWS returns with this refusal.</summary>
    private const string MalformedXmlMessage = "The XML you provided was not well-formed or did not validate against our published schema";
}
