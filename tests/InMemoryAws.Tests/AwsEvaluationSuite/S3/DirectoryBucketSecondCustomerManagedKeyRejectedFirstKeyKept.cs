// Translated from behavioral/s3/check_directory_bucket_second_customer_managed_key_rejected_first_key_kept.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-second-customer-managed-key-rejected-first-key-kept</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketSecondCustomerManagedKeyRejectedFirstKeyKept
{
    /// <summary>
    /// Once a directory bucket's default is one customer managed key, a different key is refused,
    /// the first stays the default, restating it is accepted and new objects still use it.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-second-customer-managed-key-rejected-first-key-kept")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        // The check creates KMS keys (kms:CreateKey) only to name them in S3 requests, which never reach
        // KMS here; a well-formed key ARN stands in for each.
        var regional = ctx.S3Control;
        var zonal = ctx.S3;
        var first = S3Fidelity.KmsKeyArn(ctx);
        var second = S3Fidelity.KmsKeyArn(ctx);
        var (bucket, _) = await S3Fidelity.FirstZoneDirectoryBucket(ctx, "sim2real-dbsk-");

        await S3Fidelity.PutKmsDefaultEncryption(regional, bucket, first);
        var clock = FidelityTime.StartNew();
        var stored = await StoredKey(regional, bucket);
        while (!stored.SequenceEqual([first]))
        {
            if (clock.Elapsed.TotalSeconds > 60)
            {
                throw Fail($"the first key never became the default; read {stored.Count} rule(s)");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
            stored = await StoredKey(regional, bucket);
        }

        var got = await S3Fidelity.ErrorPair(() => S3Fidelity.PutKmsDefaultEncryption(regional, bucket, second), "a second customer managed key replaced the bucket's first one");
        Ensure(
            got == ("InvalidRequest", "After an AWS KMS key has been specified for default encryption on a directory bucket, you can’t change the bucket’s default encryption to use a different KMS key"),
            $"switching to a second key answered {S3Fidelity.Repr(got)}");
        Ensure((await StoredKey(regional, bucket)).SequenceEqual([first]), "the refused key displaced the first key");

        // The identical document naming the first key is still accepted.
        await S3Fidelity.PutKmsDefaultEncryption(regional, bucket, first);
        Ensure((await StoredKey(regional, bucket)).SequenceEqual([first]), "restating the first key changed the default");

        await zonal.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "after-refusal.bin", InputStream = new MemoryStream([0x00, 0x01, .. "payload"u8]) });
        var head = await zonal.GetObjectMetadataAsync(bucket, "after-refusal.bin");
        Ensure(head.ServerSideEncryptionMethod?.Value == "aws:kms", Py.Repr(head.ServerSideEncryptionMethod?.Value));
        Ensure(head.ServerSideEncryptionKeyManagementServiceKeyId == first, "an object written after the refusal was not encrypted under the first key");
    }

    private static async Task<List<string?>> StoredKey(IAmazonS3 regional, string bucket) =>
        [.. (await S3Fidelity.DefaultEncryptionRules(regional, bucket)).Select(r => r.KmsKeyId)];
}
