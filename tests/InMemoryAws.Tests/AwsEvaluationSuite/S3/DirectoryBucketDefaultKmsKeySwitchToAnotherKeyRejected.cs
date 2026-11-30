// Translated from behavioral/s3/check_directory_bucket_default_kms_key_switch_to_another_key_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-default-kms-key-switch-to-another-key-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketDefaultKmsKeySwitchToAnotherKeyRejected
{
    private static readonly (int, string, string) SwitchRefused = (
        400,
        "InvalidRequest",
        "After an AWS KMS key has been specified for default encryption on a directory bucket, you " +
        "can’t change the bucket’s default encryption to use a different KMS key");

    /// <summary>
    /// Once a directory bucket's SSE-KMS default names a key, a switch to a different key is refused;
    /// restating the same key is accepted and new objects keep being encrypted under the first key.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-default-kms-key-switch-to-another-key-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        // The check creates KMS keys (kms:CreateKey) only to name them in S3 requests, which never reach
        // KMS here; a well-formed key ARN stands in for each.
        var control = ctx.S3Control;
        var data = ctx.S3;
        var (first, second) = (S3Fidelity.KmsKeyArn(ctx), S3Fidelity.KmsKeyArn(ctx));

        var (bucket, _) = await S3Fidelity.FirstZoneDirectoryBucket(ctx, "sim2real-dirkey");

        await S3Fidelity.PutKmsDefaultEncryption(control, bucket, first);
        Ensure(await DefaultKeyOnceSet(ctx, control, bucket, first) == first, "the directory bucket default does not name the first key");
        var before = await data.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "before-switch.txt", ContentBody = "written under the first key\n" });
        Ensure(
            (before.ServerSideEncryptionMethod?.Value, before.ServerSideEncryptionKeyManagementServiceKeyId == first) == ("aws:kms", true),
            $"the first object reports {Py.Repr(before.ServerSideEncryptionMethod?.Value)}; key is the first: {Py.Repr(before.ServerSideEncryptionKeyManagementServiceKeyId == first)}");
        var stored = await data.GetObjectMetadataAsync(bucket, "before-switch.txt");
        Ensure(
            (stored.ServerSideEncryptionMethod?.Value, stored.ServerSideEncryptionKeyManagementServiceKeyId == first) == ("aws:kms", true),
            $"the first object reads back as {Py.Repr(stored.ServerSideEncryptionMethod?.Value)}; key is the first: {Py.Repr(stored.ServerSideEncryptionKeyManagementServiceKeyId == first)}");

        var (code, status, message) = await S3Fidelity.ErrorWithStatus(
            () => S3Fidelity.PutKmsDefaultEncryption(control, bucket, second),
            "expected the request to be refused, but it was accepted");
        Ensure((status, code, message) == SwitchRefused, $"switching the default to another key answered ({status}, {Py.Repr(code)}, {Py.Repr(message)})");
        Ensure(await DefaultKey(control, bucket) == first, "the refused switch still changed the default key");

        var restated = await S3Fidelity.PutKmsDefaultEncryption(control, bucket, first);
        Ensure((int)restated.HttpStatusCode == 200, $"restating the first key answered HTTP {(int)restated.HttpStatusCode}");
        Ensure(await DefaultKey(control, bucket) == first, "restating the first key left a different default key");
        var after = await data.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "after-switch.txt", ContentBody = "written after the refused switch\n" });
        Ensure(
            (after.ServerSideEncryptionMethod?.Value, after.ServerSideEncryptionKeyManagementServiceKeyId == first) == ("aws:kms", true),
            $"the later object reports {Py.Repr(after.ServerSideEncryptionMethod?.Value)}; key is the first: {Py.Repr(after.ServerSideEncryptionKeyManagementServiceKeyId == first)}");
        var later = await data.GetObjectMetadataAsync(bucket, "after-switch.txt");
        Ensure(
            (later.ServerSideEncryptionMethod?.Value, later.ServerSideEncryptionKeyManagementServiceKeyId == first) == ("aws:kms", true),
            $"the later object reads back as {Py.Repr(later.ServerSideEncryptionMethod?.Value)}; key is the first: {Py.Repr(later.ServerSideEncryptionKeyManagementServiceKeyId == first)}");
        var head = await data.GetObjectMetadataAsync(bucket, "before-switch.txt");
        Ensure(head.ServerSideEncryptionKeyManagementServiceKeyId == first, "the object written before the refused switch changed keys");
    }

    private static async Task<string?> DefaultKey(Amazon.S3.IAmazonS3 control, string bucket) =>
        (await S3Fidelity.DefaultEncryptionRules(control, bucket))[0].KmsKeyId;

    /// <summary>The default's key, read until it is <paramref name="keyArn"/> or the bounded poll gives up.</summary>
    private static async Task<string?> DefaultKeyOnceSet(FidelityContext ctx, Amazon.S3.IAmazonS3 control, string bucket, string keyArn)
    {
        var deadline = Math.Max(10.0, Math.Min(30.0, ctx.TimeLeftSeconds - 30.0));
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var current = await DefaultKey(control, bucket);
            if (current == keyArn || clock.Elapsed.TotalSeconds > deadline)
            {
                return current;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }
}
