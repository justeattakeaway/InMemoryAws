// Translated from behavioral/s3/check_s3_analytics_xacct_put_rejected_for_an_unsupported_output_schema_version.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-analytics-xacct-put-rejected-for-an-unsupported-output-schema-version</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3AnalyticsXacctPutRejectedForAnUnsupportedOutputSchemaVersion
{
    /// <summary>The foreign account the export declares.</summary>
    private static readonly string Foreign = new('1', 12);

    /// <summary>
    /// A DataExport whose OutputSchemaVersion is `V_2` is MalformedXML with the schema's exact message.
    /// `V_1` is the only version; an emulator that accepts any version stores an export whose output
    /// contract does not exist, and one that silently rewrites it to `V_1` reports a document nobody wrote.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-analytics-xacct-put-rejected-for-an-unsupported-output-schema-version")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-ana-");
        var dest = S3Fidelity.AnalyticsDestinationArn("ver");
        var bad = S3Fidelity.AnalyticsExport("V2", dest, account: Foreign, schemaVersion: "V_2");

        var error = await S3Fidelity.Error(() => S3Fidelity.PutAnalytics(s3, bucket, bad), "the call SUCCEEDED where real AWS rejects it");
        Ensure(error.Code == "MalformedXML", $"OutputSchemaVersion 'V_2' must be rejected MalformedXML; got {Py.Repr(error.Code)}");
        const string expectedMessage = "The XML you provided was not well-formed or did not validate against our published schema";
        Ensure(error.Message == expectedMessage, $"expected message {Py.Repr(expectedMessage)}, got {Py.Repr(error.Message)}");
        var ids = await S3Fidelity.AnalyticsIds(s3, bucket);
        Ensure(ids.Count == 0, $"the rejected write must store nothing; the bucket lists {Py.Repr(ids)}");

        // Positive control: V_1 is accepted.
        await S3Fidelity.PutAnalytics(s3, bucket, S3Fidelity.AnalyticsExport("V1", dest, account: Foreign));
        ids = await S3Fidelity.AnalyticsIds(s3, bucket);
        Ensure(ids.SequenceEqual(["V1"]), $"the control write with OutputSchemaVersion 'V_1' must be listed; got {Py.Repr(ids)}");
    }
}
