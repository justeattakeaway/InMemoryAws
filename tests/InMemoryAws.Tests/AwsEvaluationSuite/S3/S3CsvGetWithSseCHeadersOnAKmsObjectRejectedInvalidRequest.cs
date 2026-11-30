// Translated from behavioral/s3/check_s3_csv_get_with_sse_c_headers_on_a_kms_object_rejected_invalid_request.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text;
using Amazon.S3.Model;
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-csv-get-with-sse-c-headers-on-a-kms-object-rejected-invalid-request</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3CsvGetWithSseCHeadersOnAKmsObjectRejectedInvalidRequest
{
    private const string Check = "s3-csv-get-with-sse-c-headers-on-a-kms-object-rejected-invalid-request";

    /// <summary>
    /// Supplying SSE-C key headers when reading an SSE-KMS object is 400 InvalidRequest.
    ///
    /// SSE-KMS objects are decrypted server-side with no caller key; a customer key on the read is
    /// an encryption parameter that does not apply. The control is the plain read.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-csv-get-with-sse-c-headers-on-a-kms-object-rejected-invalid-request")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3CsvEstate.Bucket(ctx, "sim2real-csv-ssec-", tags: S3CsvEstate.CheckTag(Check));
        await S3CsvEstate.Seed(s3, bucket);
        var ctl = await S3CsvEstate.Read(s3.GetObjectAsync(bucket, S3CsvEstate.Key));
        Ensure(Py.Equal(ctl, (200, S3CsvEstate.Csv)), $"positive control: the plain read must succeed; got {Py.Repr(ctl)}");
        var key = Encoding.ASCII.GetBytes(new string('k', 32));
        var (code, status, msg) = await S3Fidelity.BotoError(() => S3Fidelity.GetObject(s3, bucket, S3CsvEstate.Key, r =>
        {
            r.ServerSideEncryptionCustomerMethod = ServerSideEncryptionCustomerMethod.AES256;
            r.ServerSideEncryptionCustomerProvidedKey = Convert.ToBase64String(key);
        }));
        Ensure(
            (code, status, msg) == ("InvalidRequest", 400, NotApplicable),
            $"SSE-C headers on an SSE-KMS object must be 400 InvalidRequest/{Py.Repr(NotApplicable)}; "
            + $"got {Py.Repr(code)}/{status}/{Py.Repr(msg)}");
    }

    private const string NotApplicable = "The encryption parameters are not applicable to this object.";
}
