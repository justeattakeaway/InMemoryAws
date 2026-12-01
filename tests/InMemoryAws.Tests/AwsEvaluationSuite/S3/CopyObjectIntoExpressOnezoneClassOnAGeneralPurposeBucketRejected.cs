// Translated from behavioral/s3/check_copy_object_into_express_onezone_class_on_a_general_purpose_bucket_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.copy-object-into-express-onezone-class-on-a-general-purpose-bucket-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CopyObjectIntoExpressOnezoneClassOnAGeneralPurposeBucketRejected
{
    private const string Check = "copy-object-into-express-onezone-class-on-a-general-purpose-bucket-rejected";

    /// <summary>
    /// A general purpose bucket refuses CopyObject into the S3 Express One Zone class, both onto a
    /// new key and in place, leaving the source's class as it was; a copy into STANDARD_IA succeeds.
    /// </summary>
    [Test]
    [DisplayName("s3.copy-object-into-express-onezone-class-on-a-general-purpose-bucket-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.GeneralPurposeBucket(ctx, s3, "sim2real-cpyexp-", Check);

        var body = "payload kept in the standard class"u8.ToArray();
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "origin.txt", InputStream = new MemoryStream(body) });
        var want = ("InvalidStorageClass", "The storage class you specified is not valid");

        var ontoNew = await S3Fidelity.ClientError(
            () => s3.CopyObjectAsync(new CopyObjectRequest
            {
                SourceBucket = bucket,
                SourceKey = "origin.txt",
                DestinationBucket = bucket,
                DestinationKey = "express.txt",
                StorageClass = S3StorageClass.ExpressOnezone,
            }),
            "expected the request to be refused; it returned a success");
        Ensure(ontoNew == want, $"copy to a new key in EXPRESS_ONEZONE answered {S3Fidelity.Repr(ontoNew)}");
        var created = await FidelityContext.CaptureError(() => s3.GetObjectMetadataAsync(bucket, "express.txt"));
        if (created is null)
        {
            throw Fail("the refused copy still created express.txt");
        }

        var status = S3Fidelity.Botocore(created).Code;
        Ensure(status == "404", $"HeadObject on the refused copy's key answered {Py.Repr(status)}");

        var inPlace = await S3Fidelity.ClientError(
            () => s3.CopyObjectAsync(new CopyObjectRequest
            {
                SourceBucket = bucket,
                SourceKey = "origin.txt",
                DestinationBucket = bucket,
                DestinationKey = "origin.txt",
                StorageClass = S3StorageClass.ExpressOnezone,
                MetadataDirective = S3MetadataDirective.COPY,
            }),
            "expected the request to be refused; it returned a success");
        Ensure(inPlace == want, $"in-place copy to EXPRESS_ONEZONE answered {S3Fidelity.Repr(inPlace)}");
        var kept = await s3.GetObjectMetadataAsync(bucket, "origin.txt");
        Ensure(
            (kept.StorageClass?.Value ?? "STANDARD") == "STANDARD",
            $"after the refused in-place copy the source class is {Py.Repr(kept.StorageClass?.Value)}");

        await s3.CopyObjectAsync(new CopyObjectRequest
        {
            SourceBucket = bucket,
            SourceKey = "origin.txt",
            DestinationBucket = bucket,
            DestinationKey = "origin.txt",
            StorageClass = S3StorageClass.StandardInfrequentAccess,
            MetadataDirective = S3MetadataDirective.COPY,
        });
        var moved = await s3.GetObjectMetadataAsync(bucket, "origin.txt");
        Ensure(moved.StorageClass?.Value == "STANDARD_IA", $"the in-place copy to STANDARD_IA left class {Py.Repr(moved.StorageClass?.Value)}");
        var data = await S3Fidelity.GetBytes(s3, bucket, "origin.txt");
        Ensure(data.SequenceEqual(body), $"the object read back as {Py.Repr(data)} after its class change");
    }
}
