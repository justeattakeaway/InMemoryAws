// Translated from behavioral/s3/check_directory_bucket_multipart_aes256_header_on_sse_kms_default_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-multipart-aes256-header-on-sse-kms-default-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketMultipartAes256HeaderOnSseKmsDefaultRejected
{
    /// <summary>One supported S3 Express One Zone AZ id per Region (Regions and Availability Zones table).</summary>
    private static readonly Dictionary<string, string> ZoneForRegion = new(StringComparer.Ordinal)
    {
        ["us-east-1"] = "use1-az5",
        ["us-east-2"] = "use2-az2",
        ["us-west-1"] = "usw1-az1",
        ["us-west-2"] = "usw2-az3",
        ["eu-west-1"] = "euw1-az3",
        ["eu-central-1"] = "euc1-az2",
        ["ap-northeast-1"] = "apne1-az4",
    };

    private static readonly byte[] Part = [.. Enumerable.Repeat((byte)0x5a, 5 * 1024 * 1024)];

    /// <summary>
    /// A directory bucket whose default is SSE-KMS refuses a CreateMultipartUpload that asks for
    /// SSE-S3 (AES256), while a header-free upload there gets SSE-KMS and an SSE-S3 twin accepts the
    /// identical request and stores the object as AES256.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-multipart-aes256-header-on-sse-kms-default-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        if (!ZoneForRegion.TryGetValue(ctx.Region, out var zone))
        {
            throw Fail($"region {Py.Repr(ctx.Region)} has no listed S3 Express One Zone AZ id");
        }

        // The check creates a KMS key (kms:CreateKey) only to name it in S3 requests, which never reach
        // KMS here; a well-formed key ARN stands in for it.
        var ctl = ctx.S3Control;
        var s3 = ctx.S3;
        var keyArn = S3Fidelity.KmsKeyArn(ctx);

        var stem = FidelityContext.UniqueName("sim2real-mpa");
        var kmsBucket = $"{stem}k--{zone}--x-s3";
        await S3Fidelity.CreateDirectoryBucketRaw(ctl, kmsBucket, zone);
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDeleteDirectoryBucket(ctl, kmsBucket));
        await S3Fidelity.PutKmsDefaultEncryption(ctl, kmsBucket, keyArn);
        var s3Bucket = $"{stem}a--{zone}--x-s3";
        await S3Fidelity.CreateDirectoryBucketRaw(ctl, s3Bucket, zone);
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDeleteDirectoryBucket(ctl, s3Bucket));

        // Control on the SSE-KMS bucket: an upload without encryption headers takes the default.
        var inherited = await s3.InitiateMultipartUploadAsync(kmsBucket, "inherit/part.bin");
        Ensure(
            inherited.ServerSideEncryptionMethod?.Value == "aws:kms",
            $"a header-free upload reported {Py.Repr(inherited.ServerSideEncryptionMethod?.Value)}, not 'aws:kms'");

        const string target = "explicit/aes.bin";
        var refused = await S3Fidelity.ErrorWithStatus(
            () => s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest
            {
                BucketName = kmsBucket,
                Key = target,
                ServerSideEncryptionMethod = ServerSideEncryptionMethod.AES256,
            }),
            "the request was expected to be refused but returned a success");
        Ensure(
            refused == ("InvalidRequest", 400, "Session was created with ServerSideEncryption as SSE-KMS but request header specifies AES256."),
            $"an AES256 header on an SSE-KMS directory bucket answered {S3Fidelity.Repr(refused)}");

        // The header-free upload is still open, so this listing must name it beside the absent key.
        var openKeys = await PendingKeys(s3, kmsBucket);
        Ensure(openKeys.Contains("inherit/part.bin"), $"ListMultipartUploads omits the open header-free upload; keys: {Py.Repr(openKeys.Order(StringComparer.Ordinal).ToList())}");
        Ensure(!openKeys.Contains(target), "the refused request left a multipart upload on the SSE-KMS bucket");
        await s3.AbortMultipartUploadAsync(kmsBucket, "inherit/part.bin", inherited.UploadId);

        var accepted = await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest
        {
            BucketName = s3Bucket,
            Key = target,
            ServerSideEncryptionMethod = ServerSideEncryptionMethod.AES256,
        });
        Ensure(
            accepted.ServerSideEncryptionMethod?.Value == "AES256",
            $"the SSE-S3 twin reported {Py.Repr(accepted.ServerSideEncryptionMethod?.Value)} for an AES256 request");
        var etag = await S3Fidelity.UploadPartETag(s3, s3Bucket, target, accepted.UploadId, 1, Part);
        await S3Fidelity.Complete(s3, s3Bucket, target, accepted.UploadId, new PartETag(1, etag));
        var stored = await s3.GetObjectMetadataAsync(s3Bucket, target);
        Ensure(
            stored.ServerSideEncryptionMethod?.Value == "AES256",
            $"the twin's object reads {Py.Repr(stored.ServerSideEncryptionMethod?.Value)}, expected 'AES256'");
        Ensure(stored.ServerSideEncryptionKeyManagementServiceKeyId is null, "an AES256 object on the twin names a KMS key");
        Ensure(stored.ContentLength == Part.Length, $"the twin's object holds {stored.ContentLength} bytes, expected {Part.Length}");
    }

    private static async Task<HashSet<string>> PendingKeys(IAmazonS3 s3, string bucket)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        string? keyMarker = null;
        string? uploadIdMarker = null;
        while (true)
        {
            var page = await s3.ListMultipartUploadsAsync(new ListMultipartUploadsRequest { BucketName = bucket, KeyMarker = keyMarker, UploadIdMarker = uploadIdMarker });
            keys.UnionWith((page.MultipartUploads ?? []).Select(u => u.Key));
            if (page.IsTruncated != true)
            {
                return keys;
            }

            (keyMarker, uploadIdMarker) = (page.NextKeyMarker, page.NextUploadIdMarker);
        }
    }
}
