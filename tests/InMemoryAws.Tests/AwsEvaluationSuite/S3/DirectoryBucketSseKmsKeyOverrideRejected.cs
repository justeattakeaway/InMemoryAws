// Translated from behavioral/s3/check_directory_bucket_sse_kms_key_override_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-sse-kms-key-override-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketSseKmsKeyOverrideRejected
{
    private const string OverrideMessage =
        "After an AWS KMS key has been specified for default encryption on a directory bucket, you can’t change the bucket’s default encryption to use a different KMS key";

    /// <summary>
    /// Once a directory bucket's SSE-KMS default names a customer managed key, a default naming
    /// another key is refused; the first key keeps encrypting new objects and can be set again.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-sse-kms-key-override-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        // The check creates KMS keys (kms:CreateKey) only to name them in S3 requests, which never reach
        // KMS here; a well-formed key ARN stands in for each.
        var first = S3Fidelity.KmsKeyArn(ctx);
        var second = S3Fidelity.KmsKeyArn(ctx);
        var (bucket, _) = await S3Fidelity.FirstZoneDirectoryBucket(ctx, "sim2real-xkms-");
        var control = ctx.S3Control;
        var s3 = ctx.S3;

        await S3Fidelity.PutKmsDefaultEncryption(control, bucket, first);

        var got = await S3Fidelity.ErrorPair(() => S3Fidelity.PutKmsDefaultEncryption(control, bucket, second), "the call was expected to be refused but succeeded");
        (string?, string?) want = ("InvalidRequest", OverrideMessage);
        Ensure(got == want, $"switching the bucket's key gave {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(want)}");

        var rule = (await S3Fidelity.DefaultEncryptionRules(control, bucket))[0];
        Ensure(
            rule.KmsKeyId == first,
            $"after the refusal the default key is {(rule.KmsKeyId == second ? "the second key" : Py.Repr(rule.KmsKeyId))}, expected the first key");
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "ledger/after-refusal.txt", ContentBody = "entry" });
        var head = await s3.GetObjectMetadataAsync(bucket, "ledger/after-refusal.txt");
        Ensure(
            (head.ServerSideEncryptionMethod?.Value, head.ServerSideEncryptionKeyManagementServiceKeyId) == ("aws:kms", first),
            $"a new object reports {Py.Repr(head.ServerSideEncryptionMethod?.Value)} under "
            + (head.ServerSideEncryptionKeyManagementServiceKeyId == first ? "the first key" : "another key"));

        await S3Fidelity.PutKmsDefaultEncryption(control, bucket, first);
        var again = (await S3Fidelity.DefaultEncryptionRules(control, bucket))[0];
        Ensure(again.KmsKeyId == first, "re-applying the first key did not keep it");
    }
}
