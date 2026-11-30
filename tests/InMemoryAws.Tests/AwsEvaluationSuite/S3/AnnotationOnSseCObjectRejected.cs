// Translated from behavioral/s3/check_annotation_on_sse_c_object_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Security.Cryptography;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.annotation-on-sse-c-object-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class AnnotationOnSseCObjectRejected
{
    private const string SsecKeyName = "sealed/customer-key.bin";
    private const string PlainKeyName = "open/s3-managed.bin";
    private static readonly (string? Code, string? Message) SsecRefusal =
        ("InvalidRequest", "Adding metadata to object with CUSTOMER_MANAGED encryption is not supported");

    /// <summary>
    /// An object stored with a customer-provided key (SSE-C) cannot carry annotations, while an
    /// SSE-S3 object in the same bucket can; the refused annotation is never stored.
    /// </summary>
    [Test]
    [DisplayName("s3.annotation-on-sse-c-object-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-annssec-");

        // This bucket's own encryption configuration: SSE-S3 by default, SSE-C uploads allowed.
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

        var key = SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(FidelityContext.UniqueName("customer-key-")));
        var sealedPut = await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = SsecKeyName,
            ContentBody = "sealed bytes",
            ServerSideEncryptionCustomerMethod = ServerSideEncryptionCustomerMethod.AES256,
            ServerSideEncryptionCustomerProvidedKey = Convert.ToBase64String(key),
#pragma warning disable CA5351 // SSE-C sends the key's MD5.
            ServerSideEncryptionCustomerProvidedKeyMD5 = Convert.ToBase64String(MD5.HashData(key)),
#pragma warning restore CA5351
        });
        Ensure(sealedPut.ServerSideEncryptionCustomerMethod?.Value == "AES256", $"SSE-C PutObject answered {Py.Repr(sealedPut.ServerSideEncryptionCustomerMethod?.Value)}");
        var opened = await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = PlainKeyName, ContentBody = "open bytes" });
        Ensure(opened.ServerSideEncryptionMethod?.Value == "AES256", $"SSE-S3 PutObject answered {Py.Repr(opened.ServerSideEncryptionMethod?.Value)}");

        // Positive control: the SSE-S3 neighbour takes the same annotation.
        await S3Fidelity.PutAnnotation(s3, bucket, PlainKeyName, "review", "ok"u8.ToArray());
        var payload = await S3Fidelity.AnnotationPayload(s3, bucket, PlainKeyName, "review");
        Ensure(payload.SequenceEqual("ok"u8.ToArray()), $"the SSE-S3 object's annotation read back {Py.Repr(payload)}");

        var got = await S3Fidelity.ErrorPair(
            () => S3Fidelity.PutAnnotation(s3, bucket, SsecKeyName, "review", "ok"u8.ToArray()),
            "expected the annotation to be refused, but it was stored");
        Ensure(got == SsecRefusal, $"annotating the SSE-C object was refused with {S3Fidelity.Repr(got)}");

        var listed = await S3Fidelity.ListAnnotations(s3, bucket, SsecKeyName);
        var names = S3Fidelity.AnnotationNames(listed);
        Ensure(names.Count == 0, $"the SSE-C object lists annotations {Py.Repr(names)} after the refusal");
    }
}
