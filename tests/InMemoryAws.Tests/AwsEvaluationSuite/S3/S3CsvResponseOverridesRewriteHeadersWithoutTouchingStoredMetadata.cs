// Translated from behavioral/s3/check_s3_csv_response_overrides_rewrite_headers_without_touching_stored_metadata.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-csv-response-overrides-rewrite-headers-without-touching-stored-metadata</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3CsvResponseOverridesRewriteHeadersWithoutTouchingStoredMetadata
{
    /// <summary>
    /// response-content-type/-disposition/-cache-control rewrite one GET's headers, not the object:
    /// a later HeadObject still reports text/csv and no Content-Disposition or Cache-Control.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-csv-response-overrides-rewrite-headers-without-touching-stored-metadata")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3CsvEstate.Bucket(ctx, "sim2real-csv-ovr-");
        await S3CsvEstate.Seed(s3, bucket);
        const string disp = "attachment; filename=\"people.csv\"";
        using var resp = await S3Fidelity.GetObject(s3, bucket, S3CsvEstate.Key, r =>
        {
            r.ResponseHeaderOverrides.ContentType = "text/plain";
            r.ResponseHeaderOverrides.ContentDisposition = disp;
            r.ResponseHeaderOverrides.CacheControl = "no-cache";
        });
        var status = (int)resp.HttpStatusCode;
        var body = await S3Fidelity.ReadBody(resp);
        Ensure(status == 200 && body.SequenceEqual(S3CsvEstate.Csv), $"the overridden GET must still return the CSV; got {Py.Repr(status)}");
        var got = (resp.Headers.ContentType, resp.Headers.ContentDisposition, resp.Headers.CacheControl);
        Ensure(got == ("text/plain", disp, "no-cache"), $"the response must carry the three overrides; got {Py.Repr(got)}");

        var head = await s3.GetObjectMetadataAsync(bucket, S3CsvEstate.Key);
        var stored = (head.Headers.ContentType, head.Headers.ContentDisposition is not null, head.Headers.CacheControl is not null);
        Ensure(
            stored == ("text/csv", false, false),
            $"the stored object must keep text/csv and gain no disposition or cache-control; got {Py.Repr(stored)}");
    }
}
