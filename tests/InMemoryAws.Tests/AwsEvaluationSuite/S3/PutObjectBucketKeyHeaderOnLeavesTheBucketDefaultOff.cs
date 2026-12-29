// Translated from behavioral/s3/check_put_object_bucket_key_header_on_leaves_the_bucket_default_off.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.RegularExpressions;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-object-bucket-key-header-on-leaves-the-bucket-default-off</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutObjectBucketKeyHeaderOnLeavesTheBucketDefaultOff
{
    private const string Check = "put-object-bucket-key-header-on-leaves-the-bucket-default-off";

    /// <summary>
    /// A PutObject carrying the S3 Bucket Key header turns the Bucket Key on for that object only:
    /// the bucket's default stays off, and a later header-less SSE-KMS write gets no Bucket Key.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/configuring-bucket-key-object.html
    /// </summary>
    [Test]
    [DisplayName("s3.put-object-bucket-key-header-on-leaves-the-bucket-default-off")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;

        // kms:CreateKey only to name the key in S3 requests: the cloud models no KMS.
        var keyId = S3Fidelity.KmsKeyArn(ctx);
        Ensure(
            Regex.IsMatch(keyId, $"^arn:aws[a-z-]*:kms:{Regex.Escape(ctx.Region)}:{ctx.Account}:key/[0-9a-f]{{8}}-[0-9a-f]{{4}}-[0-9a-f]{{4}}-[0-9a-f]{{4}}-[0-9a-f]{{12}}$"),
            "CreateKey returned an ARN not shaped as a key in this Region and account");

        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-bkhdr-on-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        await S3SseInv.SetDefault(s3, bucket, "aws:kms", keyId, bucketKey: false);
        var before = await S3SseInv.DefaultRule(s3, bucket);
        Ensure(before.GetValueOrDefault("BucketKeyEnabled") is false, $"the bucket default was set with the Bucket Key off, read back {Py.Repr(before)}");

        var body = "ledger line written with an object-level bucket key\n"u8.ToArray();
        var put = await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = "with-header.txt",
            InputStream = new MemoryStream(body),
            ServerSideEncryptionMethod = ServerSideEncryptionMethod.AWSKMS,
            ServerSideEncryptionKeyManagementServiceKeyId = keyId,
            BucketKeyEnabled = true,
        });
        Ensure(put.BucketKeyEnabled == true, $"PutObject with the header on answered BucketKeyEnabled {Py.Repr(put.BucketKeyEnabled)}");

        var head = await s3.GetObjectMetadataAsync(bucket, "with-header.txt");
        var seen = (Sse: head.ServerSideEncryptionMethod?.Value, KeyId: head.ServerSideEncryptionKeyManagementServiceKeyId, BucketKey: head.BucketKeyEnabled);
        Ensure(
            seen == ("aws:kms", keyId, true),
            $"HeadObject of the header-on object reports (sse, key matches, bucket key) = {Py.Repr((seen.Sse, seen.KeyId == keyId, seen.BucketKey))}");
        using (var read = await s3.GetObjectAsync(bucket, "with-header.txt"))
        {
            Ensure((await S3Fidelity.ReadBody(read)).SequenceEqual(body), "the Bucket Key object did not read back its own bytes");
            Ensure(read.BucketKeyEnabled == true, $"GetObject of the header-on object reports BucketKeyEnabled {Py.Repr(read.BucketKeyEnabled)}");
        }

        var after = await S3SseInv.DefaultRule(s3, bucket);
        Ensure(Py.Equal(after, before), $"the object-level header changed the bucket default: {Py.Repr(before)} -> {Py.Repr(after)}");

        var plain = await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "without-header.txt", InputStream = new MemoryStream("follows the bucket default\n"u8.ToArray()) });
        Ensure(plain.BucketKeyEnabled is null, $"a header-less write into a Bucket-Key-off bucket answered BucketKeyEnabled {Py.Repr(plain.BucketKeyEnabled)}");
        var plainHead = await s3.GetObjectMetadataAsync(bucket, "without-header.txt");
        var plainSeen = (Sse: plainHead.ServerSideEncryptionMethod?.Value, KeyId: plainHead.ServerSideEncryptionKeyManagementServiceKeyId, BucketKey: plainHead.BucketKeyEnabled);
        Ensure(
            plainSeen == ("aws:kms", keyId, null),
            $"the header-less object reports (sse, key matches, bucket key) = {Py.Repr((plainSeen.Sse, plainSeen.KeyId == keyId, plainSeen.BucketKey))}");
    }
}
