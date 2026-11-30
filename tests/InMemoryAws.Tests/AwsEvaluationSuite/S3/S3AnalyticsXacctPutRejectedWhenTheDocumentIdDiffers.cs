// Translated from behavioral/s3/check_s3_analytics_xacct_put_rejected_when_the_document_id_differs.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-analytics-xacct-put-rejected-when-the-document-id-differs</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3AnalyticsXacctPutRejectedWhenTheDocumentIdDiffers
{
    /// <summary>The foreign account the export declares.</summary>
    private static readonly string Foreign = new('1', 12);

    /// <summary>The exact message real AWS returns with the MalformedXML refusal.</summary>
    private const string MalformedXmlMessage = "The XML you provided was not well-formed or did not validate against our published schema";

    /// <summary>The exact message real AWS returns when a configuration Id is not on the bucket.</summary>
    private const string NoSuchConfigMessage = "The specified configuration does not exist.";

    /// <summary>
    /// A document Id disagreeing with the Id query parameter is MalformedXML, and a dedicated Get finds
    /// nothing stored under EITHER candidate Id — not just absent from the aggregate list.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-analytics-xacct-put-rejected-when-the-document-id-differs")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-ana-");
        var dest = S3Fidelity.AnalyticsDestinationArn("idm");

        var error = await S3Fidelity.Error(
            () => S3Fidelity.PutAnalytics(s3, bucket, S3Fidelity.AnalyticsExport("DocumentId", dest, account: Foreign), id: "ParamId"),
            "the call SUCCEEDED where real AWS rejects it");
        Ensure(error.Code == "MalformedXML", $"a document Id differing from the Id parameter must be rejected MalformedXML; got {Py.Repr(error.Code)}");
        Ensure(
            error.Message == MalformedXmlMessage,
            $"the MalformedXML refusal must carry the exact message {Py.Repr(MalformedXmlMessage)}; got {Py.Repr(error.Message)}");

        // Neither candidate address holds anything: a per-id Get on BOTH the query parameter and the
        // document's own Id must answer NoSuchConfiguration, not just be missing from the aggregate list.
        // The .NET SDK answers GetBucketAnalyticsConfiguration's 404 as an empty success; the refusal is read off the wire.
        foreach (var cid in new[] { "ParamId", "DocumentId" })
        {
            error = await S3Fidelity.AnalyticsGetError(ctx, bucket, cid);
            Ensure(
                error.Code == "NoSuchConfiguration",
                $"Get on {Py.Repr(cid)} must find nothing after the mismatched write is rejected; got {Py.Repr(error.Code)}");
            Ensure(
                error.Message == NoSuchConfigMessage,
                $"NoSuchConfiguration for {Py.Repr(cid)} must carry the exact message {Py.Repr(NoSuchConfigMessage)}; got {Py.Repr(error.Message)}");
        }

        var ids = await S3Fidelity.AnalyticsIds(s3, bucket);
        Ensure(ids.Count == 0, $"the rejected write must store nothing under either Id; the bucket lists {Py.Repr(ids)}");

        // Positive control: the same document with matching Ids is accepted and listed.
        await S3Fidelity.PutAnalytics(s3, bucket, S3Fidelity.AnalyticsExport("DocumentId", dest, account: Foreign));
        ids = await S3Fidelity.AnalyticsIds(s3, bucket);
        Ensure(ids.SequenceEqual(["DocumentId"]), $"the control write with matching Ids must be listed; got {Py.Repr(ids)}");
    }
}
