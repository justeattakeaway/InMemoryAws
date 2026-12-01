// Translated from behavioral/s3/check_s3_analytics_xacct_put_rejected_for_a_lowercase_export_format.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-analytics-xacct-put-rejected-for-a-lowercase-export-format</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3AnalyticsXacctPutRejectedForALowercaseExportFormat
{
    /// <summary>The foreign account the export declares.</summary>
    private static readonly string Foreign = new('1', 12);

    /// <summary>The exact message real AWS returns with the MalformedXML refusal.</summary>
    private const string MalformedXmlMessage = "The XML you provided was not well-formed or did not validate against our published schema";

    /// <summary>
    /// An export Format of `csv` (lower case) is MalformedXML with S3's own message — the comparison
    /// against the closed enum is case-sensitive and the SDK sends it unvalidated — while the same
    /// document with `CSV` is accepted and stores.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-analytics-xacct-put-rejected-for-a-lowercase-export-format")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-ana-");
        var dest = S3Fidelity.AnalyticsDestinationArn("fmt");
        var bad = S3Fidelity.AnalyticsExport("LowerCase", dest, account: Foreign, format: "csv");

        var error = await S3Fidelity.Error(() => S3Fidelity.PutAnalytics(s3, bucket, bad), "the call succeeded where real AWS rejects it");
        Ensure(
            (error.Code, error.Message) == ("MalformedXML", MalformedXmlMessage),
            $"Format 'csv' must be rejected MalformedXML with S3's own message; got {Py.Repr((error.Code, error.Message))}");
        var ids = await S3Fidelity.AnalyticsIds(s3, bucket);
        Ensure(ids.Count == 0, $"the rejected write must store nothing; the bucket lists {Py.Repr(ids)}");

        // Positive control: Format 'CSV' is accepted.
        await S3Fidelity.PutAnalytics(s3, bucket, S3Fidelity.AnalyticsExport("UpperCase", dest, account: Foreign));
        ids = await S3Fidelity.AnalyticsIds(s3, bucket);
        Ensure(ids.SequenceEqual(["UpperCase"]), $"the control write with Format 'CSV' must be listed; got {Py.Repr(ids)}");
    }
}
