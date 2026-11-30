// Translated from behavioral/s3/check_s3_default_encryption_change_applies_only_to_objects_written_after_it.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.RegularExpressions;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-default-encryption-change-applies-only-to-objects-written-after-it</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3DefaultEncryptionChangeAppliesOnlyToObjectsWrittenAfterIt
{
    private const string Check = "s3-default-encryption-change-applies-only-to-objects-written-after-it";

    /// <summary>
    /// Replacing an SSE-KMS bucket default with SSE-S3 (DeleteBucketEncryption) re-encrypts nothing:
    /// an object written before keeps aws:kms, its key and bucket key, and only later writes are AES256.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/bucket-encryption.html
    /// </summary>
    [Test]
    [DisplayName("s3.s3-default-encryption-change-applies-only-to-objects-written-after-it")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real-check", Check, "sim2real-encnew-");
        await S3SseInv.SetDefault(s3, bucket, "aws:kms", bucketKey: true);

        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "before.txt", ContentBody = "written under SSE-KMS" });
        var before = await S3Fidelity.HeadObject(s3, bucket, "before.txt");
        var keyId = before.ServerSideEncryptionKeyManagementServiceKeyId ?? string.Empty;
        var keyArn = $@"arn:aws[a-z-]*:kms:{Regex.Escape(ctx.Region)}:{ctx.Account}:key/[0-9a-f-]{{36}}";
        Ensure(Regex.IsMatch(keyId, $"^(?:{keyArn})$", RegexOptions.None, TimeSpan.FromSeconds(1)), $"the SSE-KMS object must name a key ARN; got {Py.Repr(keyId)}");
        Ensure(
            (before.ServerSideEncryptionMethod?.Value, before.BucketKeyEnabled) == ("aws:kms", true),
            $"the object written under the KMS default must be aws:kms with a bucket key; got {Py.Repr((before.ServerSideEncryptionMethod?.Value, before.BucketKeyEnabled))}");

        await s3.DeleteBucketEncryptionAsync(new DeleteBucketEncryptionRequest { BucketName = bucket });
        var rule = (await s3.GetBucketEncryptionAsync(new GetBucketEncryptionRequest { BucketName = bucket })).ServerSideEncryptionConfiguration.ServerSideEncryptionRules[0];
        Ensure(
            Py.Equal(S3SseInv.ByDefault(rule.ServerSideEncryptionByDefault), new Dictionary<string, object?> { ["SSEAlgorithm"] = "AES256" }),
            $"the bucket default must now be SSE-S3; got {Py.Repr(S3SseInv.Rule(rule))}");

        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "after.txt", ContentBody = "written under SSE-S3" });
        var after = await S3Fidelity.HeadObject(s3, bucket, "after.txt");
        Ensure(
            after.ServerSideEncryptionMethod?.Value == "AES256" && after.ServerSideEncryptionKeyManagementServiceKeyId is null,
            $"a write after the change must be SSE-S3 with no key id; got {Py.Repr((after.ServerSideEncryptionMethod?.Value, after.ServerSideEncryptionKeyManagementServiceKeyId))}");

        var again = await S3Fidelity.HeadObject(s3, bucket, "before.txt");
        var got = (again.ServerSideEncryptionMethod?.Value, again.ServerSideEncryptionKeyManagementServiceKeyId, again.BucketKeyEnabled);
        Ensure(got == ("aws:kms", keyId, true), $"changing the default must not re-encrypt the existing object; it now reports {Py.Repr(got)}");
        var body = await S3Fidelity.GetBytes(s3, bucket, "before.txt");
        Ensure(body.AsSpan().SequenceEqual("written under SSE-KMS"u8), $"the SSE-KMS object must still decrypt; got {Py.Repr(body)}");
    }
}
