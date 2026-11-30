// Translated from behavioral/s3/check_s3_csvcols_object_put_without_content_type_defaults_to_binary_octet_stream.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3CsvColsEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-csvcols-object-put-without-content-type-defaults-to-binary-octet-stream</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3CsvcolsObjectPutWithoutContentTypeDefaultsToBinaryOctetStream
{
    /// <summary>
    /// A CSV put with no Content-Type reads back as binary/octet-stream, not a type guessed from the
    /// .csv key, while the seed put as text/csv keeps that type.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-csvcols-object-put-without-content-type-defaults-to-binary-octet-stream")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var (bucket, _) = await Carve(ctx);
        const string other = "untyped/products.csv";
        await S3Fidelity.PutWithoutContentType(ctx, bucket, other, SeedBytes);

        var typed = (await s3.GetObjectMetadataAsync(bucket, SeedKey)).Headers.ContentType;
        Ensure(typed == "text/csv", $"positive control: the seed was put as text/csv; HEAD reports {Py.Repr(typed)}");
        var untyped = (await s3.GetObjectMetadataAsync(bucket, other)).Headers.ContentType;
        Ensure(
            untyped == "binary/octet-stream",
            "an object put with no Content-Type must default to binary/octet-stream, not a type guessed "
            + $"from its .csv suffix; HEAD reports {Py.Repr(untyped)}");
    }
}
