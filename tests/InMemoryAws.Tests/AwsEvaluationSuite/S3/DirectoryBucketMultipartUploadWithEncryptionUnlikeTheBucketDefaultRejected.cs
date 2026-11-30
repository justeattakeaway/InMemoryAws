// Translated from behavioral/s3/check_directory_bucket_multipart_upload_with_encryption_unlike_the_bucket_default_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-multipart-upload-with-encryption-unlike-the-bucket-default-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketMultipartUploadWithEncryptionUnlikeTheBucketDefaultRejected
{
    private const string Check = "directory-bucket-multipart-upload-with-encryption-unlike-the-bucket-default-rejected";

    private static readonly (string?, string?) KmsAgainstS3 =
        ("InvalidRequest", "Session was created with ServerSideEncryption as AES256 but request header specifies SSE-KMS.");

    private static readonly (string?, string?) S3AgainstKms =
        ("InvalidRequest", "Session was created with ServerSideEncryption as SSE-KMS but request header specifies AES256.");

    /// <summary>
    /// A directory bucket refuses CreateMultipartUpload whose SSE headers differ from its default
    /// (SSE-KMS under SSE-S3, AES256 under SSE-KMS), starting no upload; the same request sent to a
    /// twin bucket whose default it matches starts one.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-multipart-upload-with-encryption-unlike-the-bucket-default-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        // The check creates a KMS key (kms:CreateKey) only to name it in S3 requests, which never reach
        // KMS here; a well-formed key ARN stands in for it.
        var control = ctx.S3Control;
        var s3 = ctx.S3;
        var keyId = S3Fidelity.KmsKeyArn(ctx);
        var (s3Default, zoneId) = await DirectoryBucket(ctx, control, S3Fidelity.AvailabilityZoneIds(ctx).Order(StringComparer.Ordinal));
        var (kmsDefault, _) = await DirectoryBucket(ctx, control, [zoneId]);

        // Set before any object call, so the first session on this bucket opens under SSE-KMS.
        await S3Fidelity.PutKmsDefaultEncryption(control, kmsDefault, keyId);
        var rule = await S3Fidelity.DefaultEncryptionRules(control, kmsDefault);
        Ensure(rule.Count > 0 && rule[0].Algorithm == "aws:kms", $"the twin bucket's default encryption reads {Py.Repr(rule.Select(r => r.Algorithm).ToList())}");

        var ok = await Start(ctx, s3, s3Default, "aes.bin", ServerSideEncryptionMethod.AES256, null);
        Ensure(ok.ServerSideEncryptionMethod?.Value == "AES256", $"AES256 headers under the SSE-S3 default reported {Py.Repr(ok.ServerSideEncryptionMethod?.Value)}");
        var got = await S3Fidelity.ErrorPair(() => s3.InitiateMultipartUploadAsync(Request(s3Default, "kms.bin", ServerSideEncryptionMethod.AWSKMS, keyId)), "expected a refusal, but the call succeeded");
        Ensure(got == KmsAgainstS3, $"SSE-KMS headers under an SSE-S3 default gave {S3Fidelity.Repr(got)}");

        ok = await Start(ctx, s3, kmsDefault, "kms.bin", ServerSideEncryptionMethod.AWSKMS, keyId);
        Ensure(
            (ok.ServerSideEncryptionMethod?.Value, ok.ServerSideEncryptionKeyManagementServiceKeyId) == ("aws:kms", keyId),
            $"SSE-KMS headers under the SSE-KMS default reported {Py.Repr(ok.ServerSideEncryptionMethod?.Value)} "
            + $"with {(ok.ServerSideEncryptionKeyManagementServiceKeyId == keyId ? "the bucket key" : "another key")}");
        got = await S3Fidelity.ErrorPair(() => s3.InitiateMultipartUploadAsync(Request(kmsDefault, "aes.bin", ServerSideEncryptionMethod.AES256, null)), "expected a refusal, but the call succeeded");
        Ensure(got == S3AgainstKms, $"AES256 headers under an SSE-KMS default gave {S3Fidelity.Repr(got)}");

        foreach (var (bucket, want) in new[] { (s3Default, "aes.bin"), (kmsDefault, "kms.bin") })
        {
            var keys = await UploadKeys(s3, bucket);
            Ensure(keys.SequenceEqual([want]), $"in-progress uploads are under {Py.Repr(keys)}; expected only the accepted {Py.Repr(new[] { want })}");
        }
    }

    private static InitiateMultipartUploadRequest Request(string bucket, string key, ServerSideEncryptionMethod method, string? keyId) => new()
    {
        BucketName = bucket,
        Key = key,
        ServerSideEncryptionMethod = method,
        ServerSideEncryptionKeyManagementServiceKeyId = keyId,
    };

    private static async Task<InitiateMultipartUploadResponse> Start(FidelityContext ctx, IAmazonS3 s3, string bucket, string key, ServerSideEncryptionMethod method, string? keyId)
    {
        var started = await s3.InitiateMultipartUploadAsync(Request(bucket, key, method, keyId));
        ctx.OnCleanup(S3Fidelity.AbortUnlessGone(s3, bucket, key, started.UploadId));
        return started;
    }

    /// <summary><c>_upload_keys</c>: keys of the bucket's in-progress multipart uploads, sorted.</summary>
    private static async Task<List<string>> UploadKeys(IAmazonS3 s3, string bucket)
    {
        var listing = await s3.ListMultipartUploadsAsync(new ListMultipartUploadsRequest { BucketName = bucket });
        return [.. (listing.MultipartUploads ?? []).Select(u => u.Key).Order(StringComparer.Ordinal)];
    }

    /// <summary><c>_directory_bucket</c>: a directory bucket in the first of the zones that accepts one, tagged with the check.</summary>
    private static async Task<(string Bucket, string Zone)> DirectoryBucket(FidelityContext ctx, IAmazonS3 control, IEnumerable<string> zoneIds)
    {
        var stem = FidelityContext.UniqueName("sim2real-dmpu");
        var refusals = new List<string>();
        foreach (var zone in zoneIds)
        {
            var name = $"{stem}--{zone}--x-s3";
            var error = await FidelityContext.CaptureError(() => S3Fidelity.CreateDirectoryBucketRaw(
                control, name, S3Fidelity.DirectoryConfiguration(zone, tags: [new Tag { Key = "sim2real", Value = Check }])));
            if (error is null)
            {
                ctx.OnCleanup(S3Fidelity.DeleteBucketTeardown(control, name));
                return (name, zone);
            }

            refusals.Add($"({Py.Repr(zone)}, {Py.Repr(error.Code)})");
        }

        throw Fail($"no Availability Zone accepted a directory bucket: [{string.Join(", ", refusals)}]");
    }
}
