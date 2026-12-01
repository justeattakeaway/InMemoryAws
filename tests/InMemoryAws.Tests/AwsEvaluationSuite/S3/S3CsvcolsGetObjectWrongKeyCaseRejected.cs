// Translated from behavioral/s3/check_s3_csvcols_get_object_wrong_key_case_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3CsvColsEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-csvcols-get-object-wrong-key-case-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3CsvcolsGetObjectWrongKeyCaseRejected
{
    /// <summary>
    /// Keys are case-sensitive: GET Products.csv is rejected NoSuchKey while products.csv downloads.
    ///
    /// The positive control proves the lower-case key exists in the same bucket, so the refusal is
    /// about case and not about the key being absent altogether.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-csvcols-get-object-wrong-key-case-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var (bucket, _) = await Carve(ctx);
        var (body, _) = await GetBytes(s3, bucket, SeedKey);
        Ensure(body.AsSpan().SequenceEqual(SeedBytes), $"positive control: {Py.Repr(SeedKey)} downloads; got {Py.Repr(body[..Math.Min(80, body.Length)])}");
        var code = (await S3Fidelity.Error(() => s3.GetObjectAsync(bucket, "Products.csv"))).Code;
        Ensure(code == "NoSuchKey", $"a key differing only in case must be NoSuchKey; got {Py.Repr(code)}");
    }
}
