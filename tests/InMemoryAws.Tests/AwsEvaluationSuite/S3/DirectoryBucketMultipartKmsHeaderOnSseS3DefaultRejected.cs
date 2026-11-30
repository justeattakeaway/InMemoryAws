// Translated from behavioral/s3/check_directory_bucket_multipart_kms_header_on_sse_s3_default_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-multipart-kms-header-on-sse-s3-default-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketMultipartKmsHeaderOnSseS3DefaultRejected
{
    /// <summary>Supported S3 Express One Zone AZ ids, from the Regions and Availability Zones table.</summary>
    private static readonly Dictionary<string, string> ExpressZones = new(StringComparer.Ordinal)
    {
        ["us-east-1"] = "use1-az4",
        ["us-east-2"] = "use2-az1",
        ["us-west-1"] = "usw1-az1",
        ["us-west-2"] = "usw2-az1",
        ["eu-west-1"] = "euw1-az1",
        ["eu-central-1"] = "euc1-az1",
        ["ap-northeast-1"] = "apne1-az1",
        ["ap-southeast-1"] = "apse1-az1",
        ["ap-southeast-2"] = "apse2-az1",
    };

    private static readonly byte[] Body = [.. Enumerable.Repeat((byte)'k', 5 * 1024 * 1024)];

    /// <summary>
    /// A directory bucket refuses a CreateMultipartUpload asking for SSE-KMS while its default is
    /// SSE-S3; on a twin whose default names that key the identical request succeeds and the object
    /// is stored under it.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-multipart-kms-header-on-sse-s3-default-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        if (!ExpressZones.TryGetValue(ctx.Region, out var zone))
        {
            throw Fail($"no S3 Express One Zone AZ id is listed for region {Py.Repr(ctx.Region)}");
        }

        // The check creates a KMS key (kms:CreateKey) only to name it in S3 requests, which never reach
        // KMS here; a well-formed key ARN stands in for it.
        var ctl = ctx.S3Control;
        var s3 = ctx.S3;
        var keyId = S3Fidelity.KmsKeyArn(ctx);

        var stem = FidelityContext.UniqueName("sim2real-mpk");
        var twin = $"{stem}k--{zone}--x-s3";
        await S3Fidelity.CreateDirectoryBucketRaw(ctl, twin, zone);
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDeleteDirectoryBucket(ctl, twin));
        await S3Fidelity.PutKmsDefaultEncryption(ctl, twin, keyId);
        var bucket = $"{stem}s--{zone}--x-s3";
        await S3Fidelity.CreateDirectoryBucketRaw(ctl, bucket, zone);
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDeleteDirectoryBucket(ctl, bucket));

        // Positive control: no encryption headers inherit the SSE-S3 default.
        const string plainKey = "control/plain.bin";
        var plain = await s3.InitiateMultipartUploadAsync(bucket, plainKey);
        Ensure(plain.ServerSideEncryptionMethod?.Value == "AES256", $"a header-free upload reported {Py.Repr(plain.ServerSideEncryptionMethod?.Value)}, expected 'AES256'");

        const string kmsKey = "kms/object.bin";
        InitiateMultipartUploadRequest Request(string b) => new()
        {
            BucketName = b,
            Key = kmsKey,
            ServerSideEncryptionMethod = ServerSideEncryptionMethod.AWSKMS,
            ServerSideEncryptionKeyManagementServiceKeyId = keyId,
        };
        var refused = await S3Fidelity.ErrorWithStatus(() => s3.InitiateMultipartUploadAsync(Request(bucket)), "expected a refusal, but the call succeeded");
        Ensure(
            refused == ("InvalidRequest", 400, "Session was created with ServerSideEncryption as AES256 but request header specifies SSE-KMS."),
            $"SSE-KMS headers on an SSE-S3 directory bucket answered {S3Fidelity.Repr(refused)}");

        // One listing while the control upload is still open: it must show the control and not the
        // refused key, so an empty listing cannot pass as absence.
        var listing = await s3.ListMultipartUploadsAsync(new ListMultipartUploadsRequest { BucketName = bucket });
        var keys = (listing.MultipartUploads ?? []).Select(u => (u.Key, u.UploadId)).ToList();
        Ensure(
            keys.Contains((plainKey, plain.UploadId)),
            $"ListMultipartUploads does not show the open header-free upload; keys: {Py.Repr(keys.Select(k => k.Key).Order(StringComparer.Ordinal).ToList())}");
        var stray = keys.Where(k => k.Key == kmsKey).Select(k => k.Key).ToList();
        Ensure(stray.Count == 0, $"the refused request left an upload behind: {Py.Repr(stray)}");
        await s3.AbortMultipartUploadAsync(bucket, plainKey, plain.UploadId);

        var started = await s3.InitiateMultipartUploadAsync(Request(twin));
        Ensure(started.ServerSideEncryptionMethod?.Value == "aws:kms", $"the twin's matching request reported {Py.Repr(started.ServerSideEncryptionMethod?.Value)}");
        var etag = await S3Fidelity.UploadPartETag(s3, twin, kmsKey, started.UploadId, 1, Body);
        await S3Fidelity.Complete(s3, twin, kmsKey, started.UploadId, new PartETag(1, etag));
        var head = await s3.GetObjectMetadataAsync(twin, kmsKey);
        Ensure(head.ServerSideEncryptionMethod?.Value == "aws:kms", $"the completed object reads {Py.Repr(head.ServerSideEncryptionMethod?.Value)}, expected 'aws:kms'");
        Ensure(
            head.ServerSideEncryptionKeyManagementServiceKeyId == keyId,
            "the completed object names a different key than the bucket default: "
            + (head.ServerSideEncryptionKeyManagementServiceKeyId is null ? "absent" : "another key"));
        Ensure(head.ContentLength == Body.Length, $"the completed object holds {head.ContentLength} bytes, expected {Body.Length}");
    }
}
