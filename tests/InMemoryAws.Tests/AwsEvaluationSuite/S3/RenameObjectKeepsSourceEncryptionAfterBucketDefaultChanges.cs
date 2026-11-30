// Translated from behavioral/s3/check_rename_object_keeps_source_encryption_after_bucket_default_changes.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.rename-object-keeps-source-encryption-after-bucket-default-changes</summary>
[Category("AwsEvaluationSuite")]
public sealed class RenameObjectKeepsSourceEncryptionAfterBucketDefaultChanges
{
    /// <summary>
    /// Renaming an SSE-S3 object keeps SSE-S3 after the directory bucket's default turns to
    /// SSE-KMS, while a new upload takes the KMS default; the old key is gone and the bytes move.
    /// </summary>
    [Test]
    [DisplayName("s3.rename-object-keeps-source-encryption-after-bucket-default-changes")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var control = ctx.S3Control;
        var s3 = ctx.S3;

        // The check creates a KMS key (kms:CreateKey) only to name it in S3 requests, which never reach
        // KMS here; a well-formed key ARN stands in for it.
        var keyArn = S3Fidelity.KmsKeyArn(ctx);
        var (bucket, _) = await S3Fidelity.CreateDirectoryBucket(
            ctx, control, FidelityContext.UniqueName("sim2real-rnenc-").ToLowerInvariant(), S3Fidelity.AvailabilityZoneIds(ctx));

        var original = "written while the bucket default was SSE-S3\n"u8.ToArray();
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "before/report.txt", InputStream = new MemoryStream(original) });
        var first = await s3.GetObjectMetadataAsync(bucket, "before/report.txt");
        Ensure(first.ServerSideEncryptionMethod?.Value == "AES256", $"an upload under the initial default reports {Py.Repr(first.ServerSideEncryptionMethod?.Value)}");

        await S3Fidelity.PutKmsDefaultEncryption(control, bucket, keyArn);
        var rules = await S3Fidelity.DefaultEncryptionRules(control, bucket);
        var defaults = rules[0];
        Ensure(
            defaults == ("aws:kms", keyArn),
            $"the bucket default reads back as {Py.Repr(defaults.Algorithm)} with a key that {(defaults.KmsKeyId == keyArn ? "matches" : "does not match")} the one set");

        // A zonal session carries the bucket default it was created under, so open a new one.
        s3 = ctx.S3Client(fresh: true);
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "after/fresh.txt", ContentBody = "written under the KMS default\n" });
        var fresh = await s3.GetObjectMetadataAsync(bucket, "after/fresh.txt");
        Ensure(
            (fresh.ServerSideEncryptionMethod?.Value, fresh.ServerSideEncryptionKeyManagementServiceKeyId) == ("aws:kms", keyArn),
            $"a new upload reports {Py.Repr(fresh.ServerSideEncryptionMethod?.Value)}; its key {(fresh.ServerSideEncryptionKeyManagementServiceKeyId == keyArn ? "matches" : "does not match")} the default");
        await s3.RenameObjectAsync(new RenameObjectRequest { BucketName = bucket, Key = "moved/report.txt", RenameSource = "before/report.txt" });
        var moved = await s3.GetObjectMetadataAsync(bucket, "moved/report.txt");
        Ensure(
            (moved.ServerSideEncryptionMethod?.Value, moved.ServerSideEncryptionKeyManagementServiceKeyId) == ("AES256", null),
            $"the renamed object reports {Py.Repr(moved.ServerSideEncryptionMethod?.Value)} "
            + $"(KMS key present: {(moved.ServerSideEncryptionKeyManagementServiceKeyId is not null ? "True" : "False")}); expected AES256 kept");
        var body = await S3Fidelity.GetBytes(s3, bucket, "moved/report.txt");
        Ensure(body.SequenceEqual(original), $"the renamed object holds {Py.Repr(body)}, expected {Py.Repr(original)}");
        var old = await S3Fidelity.ErrorWithStatus(() => s3.GetObjectAsync(bucket, "before/report.txt"), "expected the call to fail, but it returned a success");
        Ensure(old == ("NoSuchKey", 404, "The specified key does not exist."), $"reading the source key after the rename answered {S3Fidelity.Repr(old)}");
        var keys = await S3Fidelity.SortedKeys(s3, bucket);
        Ensure(keys.SequenceEqual(["after/fresh.txt", "moved/report.txt"]), $"the bucket lists {Py.Repr(keys)}");
    }
}
