// Translated from behavioral/s3/check_s3_csv_presigned_sigv2_url_for_an_sse_kms_object_rejected_invalid_argument.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-csv-presigned-sigv2-url-for-an-sse-kms-object-rejected-invalid-argument</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3CsvPresignedSigv2UrlForAnSseKmsObjectRejectedInvalidArgument
{
    private const string Check = "s3-csv-presigned-sigv2-url-for-an-sse-kms-object-rejected-invalid-argument";

    /// <summary>
    /// A SigV2 presigned URL for an SSE-KMS object is 400 InvalidArgument; the same URL form
    /// reads an SSE-S3 object. S3 refuses any request touching an SSE-KMS object unless it is
    /// SigV4-signed, and the SSE-S3 control pins the refusal to the encryption, not the signature.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-csv-presigned-sigv2-url-for-an-sse-kms-object-rejected-invalid-argument")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var kms = await S3CsvEstate.Bucket(ctx, "sim2real-csv-p2k-", tags: S3CsvEstate.CheckTag(Check));
        var plain = await S3CsvEstate.Bucket(ctx, "sim2real-csv-p2s-", kms: false, versioned: false, tags: S3CsvEstate.CheckTag(Check));
        await S3CsvEstate.Seed(s3, kms);
        await S3CsvEstate.Seed(s3, plain);
        // ctx.client("s3", config=Config(signature_version="s3", s3={"addressing_style": "path"})).generate_presigned_url(...)
        var ctlUrl = S3Fidelity.PresignV2Get(ctx, plain, S3CsvEstate.Key, 300);
        Ensure(
            ctlUrl.Contains("Signature=", StringComparison.Ordinal) && !ctlUrl.Contains("X-Amz-Algorithm", StringComparison.Ordinal),
            $"the URL must be SigV2-presigned; got {Py.Repr(ctlUrl)}");
        var (status, _, body) = await S3Fidelity.Send(ctx, "GET", ctlUrl);
        Ensure(
            status == 200 && body.AsSpan().SequenceEqual(S3CsvEstate.Csv),
            $"positive control: a SigV2 URL must read an SSE-S3 object; got {status} {Py.Repr(body[..Math.Min(300, body.Length)])}");
        var url = S3Fidelity.PresignV2Get(ctx, kms, S3CsvEstate.Key, 300);
        (status, _, body) = await S3Fidelity.Send(ctx, "GET", url);
        var fields = S3Fidelity.XmlFields(body);
        var got = (status, fields?.GetValueOrDefault("Code"), fields?.GetValueOrDefault("ArgumentName"));
        Ensure(
            got == (400, "InvalidArgument", "Authorization"),
            $"a SigV2 URL for an SSE-KMS object must be 400 InvalidArgument on Authorization; got {Py.Repr(got)} "
            + Py.Repr(body[..Math.Min(300, body.Length)]));
    }
}
