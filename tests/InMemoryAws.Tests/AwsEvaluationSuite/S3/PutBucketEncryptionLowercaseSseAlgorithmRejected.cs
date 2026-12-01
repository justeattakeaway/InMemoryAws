// Translated from behavioral/s3/check_put_bucket_encryption_lowercase_sse_algorithm_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-bucket-encryption-lowercase-sse-algorithm-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutBucketEncryptionLowercaseSseAlgorithmRejected
{
    private const string Check = "put-bucket-encryption-lowercase-sse-algorithm-rejected";

    private const string SchemaMessage =
        "The XML you provided was not well-formed or did not validate against our published schema";

    /// <summary>
    /// A default-encryption SSEAlgorithm differing from an allowed value only by case is refused,
    /// and objects written afterwards keep the previous default until the exact value is applied.
    /// </summary>
    [Test]
    [DisplayName("s3.put-bucket-encryption-lowercase-sse-algorithm-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);

        // boto3 sends the algorithm as written; the .NET SDK sends its constant, so while `asWritten`
        // is set the hook puts the lower-case algorithm back.
        var asWritten = false;
        var s3 = ctx.S3ClientBeforeSign(request =>
        {
            if (asWritten && request.OriginalRequest is PutBucketEncryptionRequest)
            {
                S3Fidelity.ReplaceInRequestBody(request, "<SSEAlgorithm>AES256<", "<SSEAlgorithm>aes256<");
            }
        });
        var bucket = FidelityContext.UniqueName("sim2real-behav-s3-ssecase-");
        await s3.PutBucketAsync(S3Fidelity.CreateBucketRequest(ctx, bucket));
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(ctx.S3, bucket));
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = bucket, TagSet = [new Tag { Key = "sim2real", Value = Check }] });

        // Positive control: an allowed value is stored and applied to a new object.
        await s3.PutBucketEncryptionAsync(Rule(bucket, ServerSideEncryptionMethod.AWSKMS));
        var algorithm = await DefaultAlgorithm(s3, bucket);
        Ensure(algorithm == "aws:kms", $"default after the kms rule was {Py.Repr(algorithm)}, expected 'aws:kms'");
        await Put(s3, bucket, "before.txt", "written under the kms default");
        var before = await Encryption(s3, bucket, "before.txt");
        Ensure(before == "aws:kms", $"object before the refusal was encrypted with {Py.Repr(before)}");

        asWritten = true;
        (string? Code, string? Message) got;
        try
        {
            got = await S3Fidelity.ErrorPair(() => s3.PutBucketEncryptionAsync(Rule(bucket, ServerSideEncryptionMethod.AES256)), "the call was expected to be refused but returned a response");
        }
        finally
        {
            asWritten = false;
        }

        Ensure(
            got == ("MalformedXML", SchemaMessage),
            $"a lowercase 'aes256' algorithm answered {S3Fidelity.Repr(got)}, expected MalformedXML with the schema-validation message");

        var kept = await DefaultAlgorithm(s3, bucket);
        Ensure(kept == "aws:kms", $"the refused rule changed the stored default to {Py.Repr(kept)}");
        await Put(s3, bucket, "after-refusal.txt", "written after the refusal");
        var after = await Encryption(s3, bucket, "after-refusal.txt");
        Ensure(after == "aws:kms", $"an object written after the refused rule was encrypted with {Py.Repr(after)}, not 'aws:kms'");

        // The exact-case neighbour is accepted and takes effect on the data plane.
        await s3.PutBucketEncryptionAsync(Rule(bucket, ServerSideEncryptionMethod.AES256));
        await Put(s3, bucket, "after-fix.txt", "written under the AES256 default");
        var fixedAlgorithm = await Encryption(s3, bucket, "after-fix.txt");
        Ensure(fixedAlgorithm == "AES256", $"an object written after the AES256 rule was encrypted with {Py.Repr(fixedAlgorithm)}");
        var stored = await DefaultAlgorithm(s3, bucket);
        Ensure(stored == "AES256", $"stored default after the AES256 rule was {Py.Repr(stored)}");
    }

    /// <summary><c>_rule(algorithm)</c> as the request that sets it.</summary>
    private static PutBucketEncryptionRequest Rule(string bucket, ServerSideEncryptionMethod algorithm) => new()
    {
        BucketName = bucket,
        ServerSideEncryptionConfiguration = new ServerSideEncryptionConfiguration
        {
            ServerSideEncryptionRules =
            [
                new ServerSideEncryptionRule
                {
                    ServerSideEncryptionByDefault = new ServerSideEncryptionByDefault { ServerSideEncryptionAlgorithm = algorithm },
                },
            ],
        },
    };

    /// <summary><c>_default_algorithm(s3, bucket)</c>.</summary>
    private static async Task<string?> DefaultAlgorithm(IAmazonS3 s3, string bucket) =>
        (await s3.GetBucketEncryptionAsync(new GetBucketEncryptionRequest { BucketName = bucket }))
            .ServerSideEncryptionConfiguration.ServerSideEncryptionRules[0].ServerSideEncryptionByDefault.ServerSideEncryptionAlgorithm?.Value;

    private static Task<PutObjectResponse> Put(IAmazonS3 s3, string bucket, string key, string body) =>
        s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = body });

    /// <summary><c>s3.head_object(Bucket=bucket, Key=key).get("ServerSideEncryption")</c>.</summary>
    private static async Task<string?> Encryption(IAmazonS3 s3, string bucket, string key) =>
        (await s3.GetObjectMetadataAsync(bucket, key)).ServerSideEncryptionMethod?.Value;
}
