// Translated from behavioral/s3/check_put_object_bucket_key_header_off_leaves_the_bucket_default_on.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.RegularExpressions;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-object-bucket-key-header-off-leaves-the-bucket-default-on</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutObjectBucketKeyHeaderOffLeavesTheBucketDefaultOn
{
    private const string Check = "put-object-bucket-key-header-off-leaves-the-bucket-default-on";

    /// <summary>
    /// In a bucket whose SSE-KMS default turns the S3 Bucket Key on, a PutObject with the header
    /// false writes that one object without a Bucket Key; the default and later writes keep it on.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/configuring-bucket-key-object.html
    /// </summary>
    [Test]
    [DisplayName("s3.put-object-bucket-key-header-off-leaves-the-bucket-default-on")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;

        // kms:CreateKey only to name the key in S3 requests: the cloud models no KMS.
        var keyArn = S3Fidelity.KmsKeyArn(ctx);
        Ensure(
            Regex.IsMatch(keyArn, $"^arn:aws[a-z-]*:kms:{Regex.Escape(ctx.Region)}:{ctx.Account}:key/[0-9a-f]{{8}}-[0-9a-f]{{4}}-[0-9a-f]{{4}}-[0-9a-f]{{4}}-[0-9a-f]{{12}}$"),
            "CreateKey returned an ARN not shaped as a key in this Region and account");

        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-bkhdr-off-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        await S3SseInv.SetDefault(s3, bucket, "aws:kms", keyArn, bucketKey: true);
        var configured = await Rules(s3, bucket);
        Ensure(
            configured.Count == 1 && configured[0].GetValueOrDefault("BucketKeyEnabled") is true,
            $"the bucket default was set with the Bucket Key on, read back {Py.Repr(configured)}");

        var optedOut = "one object kept off the bucket key\n"u8.ToArray();
        var put = await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "opted-out.bin", InputStream = new MemoryStream(optedOut), BucketKeyEnabled = false });
        Ensure(
            put.ServerSideEncryptionMethod?.Value == "aws:kms",
            $"the opted-out write was encrypted with {Py.Repr(put.ServerSideEncryptionMethod?.Value)}, not the KMS default");
        Ensure(put.BucketKeyEnabled is null, $"PutObject with the header false answered BucketKeyEnabled {Py.Repr(put.BucketKeyEnabled)}");
        var state = await EncryptionOf(s3, bucket, "opted-out.bin");
        Ensure(
            state == ("aws:kms", keyArn, null),
            $"the opted-out object reports (sse, key matches, bucket key) = {Py.Repr((state.Sse, state.KeyId == keyArn, state.BucketKey))}");
        var fetched = await S3Fidelity.GetBytes(s3, bucket, "opted-out.bin");
        Ensure(fetched.SequenceEqual(optedOut), $"the opted-out object read back {fetched.Length} bytes, not its own");

        var still = await Rules(s3, bucket);
        Ensure(Py.Equal(still, configured), $"a per-object header false rewrote the bucket default: {Py.Repr(configured)} -> {Py.Repr(still)}");

        var follower = await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "follows-default.bin", InputStream = new MemoryStream("default applies\n"u8.ToArray()) });
        Ensure(
            follower.BucketKeyEnabled == true,
            $"a header-less write after the opt-out answered BucketKeyEnabled {Py.Repr(follower.BucketKeyEnabled)}, not the bucket default");
        var followerState = await EncryptionOf(s3, bucket, "follows-default.bin");
        Ensure(
            followerState == ("aws:kms", keyArn, true),
            $"the header-less object reports (sse, key matches, bucket key) = {Py.Repr((followerState.Sse, followerState.KeyId == keyArn, followerState.BucketKey))}");

        var firstAgain = await EncryptionOf(s3, bucket, "opted-out.bin");
        Ensure(firstAgain == state, $"a later write changed the opted-out object's encryption from {Py.Repr(state)} to {Py.Repr(firstAgain)}");
    }

    private static async Task<List<Dictionary<string, object?>>> Rules(AmazonS3Client s3, string bucket) =>
        [.. (await s3.GetBucketEncryptionAsync(new GetBucketEncryptionRequest { BucketName = bucket })).ServerSideEncryptionConfiguration.ServerSideEncryptionRules.Select(S3SseInv.Rule)];

    private static async Task<(string? Sse, string? KeyId, bool? BucketKey)> EncryptionOf(AmazonS3Client s3, string bucket, string key)
    {
        var head = await s3.GetObjectMetadataAsync(bucket, key);
        return (head.ServerSideEncryptionMethod?.Value, head.ServerSideEncryptionKeyManagementServiceKeyId, head.BucketKeyEnabled);
    }
}
