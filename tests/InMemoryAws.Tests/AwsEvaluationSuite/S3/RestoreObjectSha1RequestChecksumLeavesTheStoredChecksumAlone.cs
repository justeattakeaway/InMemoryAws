// Translated from behavioral/s3/check_restore_object_sha1_request_checksum_leaves_the_stored_checksum_alone.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Security.Cryptography;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.restore-object-sha1-request-checksum-leaves-the-stored-checksum-alone</summary>
[Category("AwsEvaluationSuite")]
public sealed class RestoreObjectSha1RequestChecksumLeavesTheStoredChecksumAlone
{
    private const string Check = "restore-object-sha1-request-checksum-leaves-the-stored-checksum-alone";
    private static readonly byte[] Data = [.. Enumerable.Repeat("cold archive record\n"u8.ToArray(), 64).SelectMany(b => b)];

    /// <summary>
    /// RestoreObject with ChecksumAlgorithm SHA1 starts the restore of a GLACIER object, and the
    /// request's SHA1 is not stored: the object keeps the SHA256 it was uploaded with and gains no SHA1.
    /// </summary>
    [Test]
    [DisplayName("s3.restore-object-sha1-request-checksum-leaves-the-stored-checksum-alone")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-rstsha1-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        const string key = "archive/record.log";
        var sha256 = Convert.ToBase64String(SHA256.HashData(Data));
        await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = key,
            InputStream = new MemoryStream(Data),
            StorageClass = S3StorageClass.Glacier,
            ChecksumAlgorithm = ChecksumAlgorithm.SHA256,
            ChecksumSHA256 = sha256,
        });

        // boto3's before-sign hook records the x-amz-checksum-sha1 it computed over the body; the
        // request goes out raw with that header so the check sees exactly what was sent.
        var body = S3Fidelity.RestoreRequestXml(2, "Bulk");
        string? header = null;
        var (startedStatus, startedCode, startedMessage) = await S3Fidelity.RestoreWithChecksum(ctx, bucket, key, body, "SHA1", sent =>
        {
            header = S3Fidelity.AnnotationChecksum("SHA1", sent);
            return header;
        });
#pragma warning disable CA5350 // The check's digest, not security.
        Ensure(header == Convert.ToBase64String(SHA1.HashData(body)), $"the restore request carried x-amz-checksum-sha1 {Py.Repr(header)}, not the SHA1 of its body");
#pragma warning restore CA5350
        Ensure(startedStatus == 202, $"RestoreObject answered {startedStatus} ({Py.Repr(startedCode)}: {Py.Repr(startedMessage)}), expected 202");

        var restore = await S3Fidelity.RestoreHeader(s3, bucket, key);
        var head = await S3Fidelity.HeadObject(s3, bucket, key, r => r.ChecksumMode = ChecksumMode.ENABLED);
        Ensure(restore == "ongoing-request=\"true\"", $"x-amz-restore is {Py.Repr(restore)} after an accepted Bulk restore, expected ongoing");
        Ensure(head.StorageClass?.Value == "GLACIER", $"StorageClass is {Py.Repr(head.StorageClass?.Value)} during the restore, expected 'GLACIER'");
        Ensure(head.ChecksumSHA256 == sha256, $"the object's stored SHA256 reads {Py.Repr(head.ChecksumSHA256)}, expected {Py.Repr(sha256)}");
        Ensure(head.ChecksumSHA1 is null, $"the restore request's SHA1 was stored on the object: {Py.Repr(head.ChecksumSHA1)}");

        var attrs = await s3.GetObjectAttributesAsync(new GetObjectAttributesRequest
        {
            BucketName = bucket,
            Key = key,
            ObjectAttributes = [ObjectAttributes.Checksum, ObjectAttributes.StorageClass],
        });
        var checksum = S3Fidelity.ChecksumDict(attrs.Checksum);
        Ensure(
            Py.Equal(checksum, new Dictionary<string, object?> { ["ChecksumSHA256"] = sha256, ["ChecksumType"] = "FULL_OBJECT" }),
            $"GetObjectAttributes Checksum is {Py.Repr(checksum)}, expected only the uploaded SHA256");

        var refusal = await S3Fidelity.Error(
            () => S3Fidelity.RestoreStatus(s3, bucket, key, 2, "Bulk", "SHA1"),
            "a second restore of the same object was accepted");
        var got = ((int)refusal.StatusCode, refusal.Code, refusal.Message);
        Ensure(
            got == (409, "RestoreAlreadyInProgress", "Object restore is already in progress"),
            $"a second SHA1 restore while the first is ongoing was answered ({got.Item1}, {Py.Repr(got.Code)}, {Py.Repr(got.Message)})");
    }
}
