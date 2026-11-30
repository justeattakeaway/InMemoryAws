// Translated from behavioral/s3/check_get_bucket_request_payment_on_directory_bucket_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.get-bucket-request-payment-on-directory-bucket-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetBucketRequestPaymentOnDirectoryBucketRejected
{
    private const string Check = "get-bucket-request-payment-on-directory-bucket-rejected";

    private const string Key = "still-served.txt";

    private static readonly byte[] Body = "directory bucket keeps serving objects\n"u8.ToArray();

    /// <summary>
    /// Requester Pays is a general-purpose bucket feature: a directory bucket refuses both reading
    /// and setting its request-payment configuration, while a general-purpose twin reads and sets it.
    /// </summary>
    [Test]
    [DisplayName("s3.get-bucket-request-payment-on-directory-bucket-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var twin = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-gppay");
        var payer = (await s3.GetBucketRequestPaymentAsync(new GetBucketRequestPaymentRequest { BucketName = twin })).Payer;
        Ensure(payer == "BucketOwner", $"a new general-purpose bucket's Payer was {Py.Repr(payer)}");
        await s3.PutBucketRequestPaymentAsync(new PutBucketRequestPaymentRequest
        {
            BucketName = twin,
            RequestPaymentConfiguration = new RequestPaymentConfiguration { Payer = "Requester" },
        });
        payer = (await s3.GetBucketRequestPaymentAsync(new GetBucketRequestPaymentRequest { BucketName = twin })).Payer;
        Ensure(payer == "Requester", $"the twin's Payer after setting Requester was {Py.Repr(payer)}");

        var directory = await S3Fidelity.DirectoryBucket(ctx, ctx.S3Control, "sim2real-dbpay");
        var got = await S3Fidelity.ErrorPair(
            () => s3.GetBucketRequestPaymentAsync(new GetBucketRequestPaymentRequest { BucketName = directory }),
            "expected a refusal, but the call answered");
        Ensure(
            got == ("MethodNotAllowed", "The specified method is not allowed against this resource."),
            $"GetBucketRequestPayment on a directory bucket raised {S3Fidelity.Repr(got)}");
        got = await S3Fidelity.ErrorPair(
            () => s3.PutBucketRequestPaymentAsync(new PutBucketRequestPaymentRequest
            {
                BucketName = directory,
                RequestPaymentConfiguration = new RequestPaymentConfiguration { Payer = "Requester" },
            }),
            "expected a refusal, but the call answered");
        Ensure(
            got == ("NotImplemented", "The information you provided implies functionality that is not implemented."),
            $"PutBucketRequestPayment on a directory bucket raised {S3Fidelity.Repr(got)}");

        await s3.PutObjectAsync(new PutObjectRequest { BucketName = directory, Key = Key, InputStream = new MemoryStream(Body) });
        var body = await S3Fidelity.GetBytes(s3, directory, Key);
        Ensure(body.SequenceEqual(Body), $"the directory bucket served {Py.Repr(body)} after the refusals, want {Py.Repr(Body)}");
    }
}
