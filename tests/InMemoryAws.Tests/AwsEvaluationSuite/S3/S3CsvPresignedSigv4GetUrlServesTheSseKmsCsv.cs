// Translated from behavioral/s3/check_s3_csv_presigned_sigv4_get_url_serves_the_sse_kms_csv.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-csv-presigned-sigv4-get-url-serves-the-sse-kms-csv</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3CsvPresignedSigv4GetUrlServesTheSseKmsCsv
{
    private const string Check = "s3-csv-presigned-sigv4-get-url-serves-the-sse-kms-csv";

    /// <summary>
    /// A SigV4 presigned GetObject URL fetched with a plain HTTP client returns 200, the SSE-KMS
    /// CSV body, Content-Type text/csv and the aws:kms encryption header.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-csv-presigned-sigv4-get-url-serves-the-sse-kms-csv")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3CsvEstate.Bucket(ctx, "sim2real-csv-psu-", tags: S3CsvEstate.CheckTag(Check));
        await S3CsvEstate.Seed(s3, bucket);
        // Path-style keeps the URL on the target's regional endpoint: the default virtual-host form
        // names the global host, which redirects for a fresh bucket outside us-east-1 and breaks the
        // signature on the follow.
        var url = S3Fidelity.Presign(ctx, "GET", bucket, S3CsvEstate.Key, 300, pathStyle: true);
        Ensure(url.Contains("X-Amz-Algorithm=AWS4-HMAC-SHA256", StringComparison.Ordinal), $"the URL must be SigV4-presigned; got {Py.Repr(url)}");
        var (status, headers, body) = await S3Fidelity.Send(ctx, "GET", url);
        Ensure(status == 200, $"the presigned URL must answer 200; got {status}: {Py.Repr(body[..Math.Min(300, body.Length)])}");
        Ensure(body.AsSpan().SequenceEqual(S3CsvEstate.Csv), $"the presigned body must be the stored CSV; got {Py.Repr(body)}");
        var got = (headers.GetValueOrDefault("content-type"), headers.GetValueOrDefault("x-amz-server-side-encryption"));
        Ensure(got == ("text/csv", "aws:kms"), $"the raw response must carry the object's headers; got {Py.Repr(got)}");
    }
}
