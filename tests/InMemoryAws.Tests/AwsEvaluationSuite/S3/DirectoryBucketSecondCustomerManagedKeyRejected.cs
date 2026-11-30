// Translated from behavioral/s3/check_directory_bucket_second_customer_managed_key_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-second-customer-managed-key-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketSecondCustomerManagedKeyRejected
{
    private const string NoChange =
        "After an AWS KMS key has been specified for default encryption on a directory bucket, you can’t change the bucket’s default encryption to use a different KMS key";

    /// <summary>
    /// Once a directory bucket's SSE-KMS default names a customer managed key, naming a different
    /// key is refused: the bucket keeps its one key, and re-sending the same key is accepted.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-second-customer-managed-key-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        // The check creates KMS keys (kms:CreateKey) only to name them in S3 requests, which never reach
        // KMS here; a well-formed key ARN stands in for each.
        var s3 = ctx.S3;
        var control = ctx.S3Control;
        var first = S3Fidelity.KmsKeyArn(ctx);
        var second = S3Fidelity.KmsKeyArn(ctx);
        var stem = FidelityContext.UniqueName("sim2real-dbkey-").ToLowerInvariant();
        var (bucket, _) = await S3Fidelity.CreateDirectoryBucket(ctx, control, stem[..Math.Min(36, stem.Length)], S3Fidelity.AvailabilityZoneIds(ctx).Order(StringComparer.Ordinal));

        await S3Fidelity.PutKmsDefaultEncryption(control, bucket, first);
        var stored = await Stored(control, bucket);
        Ensure(stored == ("aws:kms", first), $"the first key must be stored as named; read {Repr(stored)}");
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "one.txt", ContentBody = "under the first key" });

        var got = await S3Fidelity.ErrorPair(() => S3Fidelity.PutKmsDefaultEncryption(control, bucket, second), "the request was expected to be refused but succeeded");
        Ensure(got == ("InvalidRequest", NoChange), $"switching to a second customer managed key gave {S3Fidelity.Repr(got)}");

        var kept = await Stored(control, bucket);
        Ensure(kept == ("aws:kms", first), $"the refused change must leave the first key as the default; read {Repr(kept)}");
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "two.txt", ContentBody = "written after the refusal" });
        foreach (var key in new[] { "one.txt", "two.txt" })
        {
            var head = await s3.GetObjectMetadataAsync(bucket, key);
            var keyId = head.ServerSideEncryptionKeyManagementServiceKeyId;
            Ensure(
                head.ServerSideEncryptionMethod?.Value == "aws:kms" && keyId == first,
                $"{key} must be encrypted under the first key; HeadObject reported "
                + $"{Py.Repr(head.ServerSideEncryptionMethod?.Value)}, first key: {Py.Repr(keyId == first)}, second key: {Py.Repr(keyId == second)}");
        }

        await S3Fidelity.PutKmsDefaultEncryption(control, bucket, first);
        stored = await Stored(control, bucket);
        Ensure(stored == ("aws:kms", first), $"re-sending the bucket's own key must be accepted and kept; read {Repr(stored)}");
    }

    /// <summary><c>_stored</c>: the bucket's one default encryption rule.</summary>
    private static async Task<(string? Algorithm, string? KmsKeyId)> Stored(IAmazonS3 control, string bucket)
    {
        var rules = await S3Fidelity.DefaultEncryptionRules(control, bucket);
        Ensure(rules.Count == 1, $"a directory bucket holds one default encryption rule, read {rules.Count}");
        return rules[0];
    }

    private static string Repr((string? Algorithm, string? KmsKeyId) rule) =>
        $"{{'SSEAlgorithm': {Py.Repr(rule.Algorithm)}, 'KMSMasterKeyID': {Py.Repr(rule.KmsKeyId)}}}";
}
