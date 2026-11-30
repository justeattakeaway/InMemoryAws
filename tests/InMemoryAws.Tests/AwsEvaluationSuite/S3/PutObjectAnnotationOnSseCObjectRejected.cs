// Translated from behavioral/s3/check_put_object_annotation_on_sse_c_object_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Security.Cryptography;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-object-annotation-on-sse-c-object-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutObjectAnnotationOnSseCObjectRejected
{
    private static readonly (string? Code, string? Message, int Status) SseCRefusal =
        ("InvalidRequest", "Adding metadata to object with CUSTOMER_MANAGED encryption is not supported", 400);

    private static readonly (string? Code, string? Message) NoAnnotation = ("NoSuchAnnotation", "The specified annotation does not exist.");

    /// <summary>
    /// An object stored with SSE-C cannot carry an annotation: PutObjectAnnotation is refused and
    /// stores nothing, while an SSE-S3 neighbour and the same key rewritten without SSE-C accept it.
    /// </summary>
    [Test]
    [DisplayName("s3.put-object-annotation-on-sse-c-object-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-annssec-");

        // New general purpose buckets block SSE-C uploads; this bucket opts back in.
        await s3.PutBucketEncryptionAsync(new PutBucketEncryptionRequest
        {
            BucketName = bucket,
            ServerSideEncryptionConfiguration = new ServerSideEncryptionConfiguration
            {
                ServerSideEncryptionRules =
                [
                    new ServerSideEncryptionRule
                    {
                        ServerSideEncryptionByDefault = new ServerSideEncryptionByDefault { ServerSideEncryptionAlgorithm = ServerSideEncryptionMethod.AES256 },
                        BlockedEncryptionTypes = new BlockedEncryptionTypes { EncryptionType = ["NONE"] },
                    },
                ],
            },
        });

        var customerKey = RandomNumberGenerator.GetBytes(32);
        const string sealedKey = "intake/sealed-scan.txt";
        const string plain = "intake/open-scan.txt";
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = plain, ContentBody = "open scan body" });
        var stored = await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = sealedKey,
            ContentBody = "sealed scan body",
            ServerSideEncryptionCustomerMethod = ServerSideEncryptionCustomerMethod.AES256,
            ServerSideEncryptionCustomerProvidedKey = Convert.ToBase64String(customerKey),
#pragma warning disable CA5351 // SSE-C sends the key's MD5.
            ServerSideEncryptionCustomerProvidedKeyMD5 = Convert.ToBase64String(MD5.HashData(customerKey)),
#pragma warning restore CA5351
        });
        Ensure(
            stored.ServerSideEncryptionCustomerMethod?.Value == "AES256",
            $"the sealed object was not stored with SSE-C: {Py.Repr(stored.ServerSideEncryptionCustomerMethod?.Value)}");

        var note = "{\"reviewed\": true, \"by\": \"intake-desk\"}"u8.ToArray();
        var accepted = await S3Fidelity.PutAnnotation(s3, bucket, plain, "review", note);
        Ensure(
            accepted.ServerSideEncryption?.Value == "AES256",
            $"the SSE-S3 neighbour's annotation reported encryption {Py.Repr(accepted.ServerSideEncryption?.Value)}");
        var payload = await S3Fidelity.AnnotationPayload(s3, bucket, plain, "review");
        Ensure(payload.SequenceEqual(note), $"the SSE-S3 neighbour's annotation read back as {Py.Repr(payload)}");

        var got = await S3Fidelity.RefusalWithStatus(() => S3Fidelity.PutAnnotation(s3, bucket, sealedKey, "review", note));
        Ensure(got == SseCRefusal, $"annotating the SSE-C object was answered {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(SseCRefusal)}");

        var listed = await S3Fidelity.AllAnnotationNames(s3, bucket, sealedKey);
        Ensure(listed.Count == 0, $"the refused annotation is listed on the SSE-C object: {Py.Repr(listed)}");
        var missing = await S3Fidelity.ErrorPair(() => S3Fidelity.GetAnnotation(s3, bucket, sealedKey, "review"), "the call was expected to be refused but succeeded");
        Ensure(missing == NoAnnotation, $"reading the refused annotation gave {S3Fidelity.Repr(missing)}");

        // Rewriting the key without SSE-C removes the one thing that was refused.
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = sealedKey, ContentBody = "sealed scan body" });
        var retried = await S3Fidelity.PutAnnotation(s3, bucket, sealedKey, "review", note);
        Ensure(retried.AnnotationName == "review", $"the retried annotation answered {Py.Repr(retried.AnnotationName)}");
        listed = await S3Fidelity.AllAnnotationNames(s3, bucket, sealedKey);
        Ensure(listed.SequenceEqual(["review"]), $"after the rewrite the object lists annotations {Py.Repr(listed)}");
        Ensure((await S3Fidelity.AllAnnotationNames(s3, bucket, plain)).SequenceEqual(["review"]), "the SSE-S3 neighbour lost its annotation");
    }
}
