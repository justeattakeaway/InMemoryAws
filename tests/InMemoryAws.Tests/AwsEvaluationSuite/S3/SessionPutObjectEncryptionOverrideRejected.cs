// Translated from behavioral/s3/check_session_put_object_encryption_override_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.session-put-object-encryption-override-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class SessionPutObjectEncryptionOverrideRejected
{
    /// <summary>
    /// The first zone of each region's <c>_EXPRESS_ZONES</c> list: the check tries them in order and
    /// takes the first that accepts a directory bucket, which here is always the first.
    /// </summary>
    private static readonly Dictionary<string, string> ExpressZones = new()
    {
        ["us-east-1"] = "use1-az4",
        ["us-east-2"] = "use2-az1",
        ["us-west-2"] = "usw2-az1",
        ["eu-west-1"] = "euw1-az1",
        ["eu-central-1"] = "euc1-az1",
        ["ap-northeast-1"] = "apne1-az1",
    };

    /// <summary>
    /// In a directory bucket whose default is SSE-S3, a PutObject asking for SSE-KMS is refused and
    /// stores nothing, while the same PutObject with the matching AES256 header is stored as SSE-S3.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/s3-express-specifying-kms-encryption.html
    /// </summary>
    /// <remarks>The check creates a KMS key only to name its ARN; the cloud models no KMS, so a stand-in ARN names it.</remarks>
    [Test]
    [DisplayName("s3.session-put-object-encryption-override-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var data = ctx.S3;
        var key = S3Fidelity.KmsKeyArn(ctx);
        var bucket = await S3Fidelity.ZonalDirectoryBucket(ctx, "sim2real-putenc-", ExpressZones);
        const string name = "override/report.csv";
        var payload = "id,total\n1,42\n"u8.ToArray();
        const string accepted = "the call was accepted";

        var got = await S3Fidelity.ClientError(
            () => data.PutObjectAsync(new PutObjectRequest
            {
                BucketName = bucket,
                Key = name,
                InputStream = new MemoryStream(payload),
                ServerSideEncryptionMethod = ServerSideEncryptionMethod.AWSKMS,
                ServerSideEncryptionKeyManagementServiceKeyId = key,
            }),
            accepted);
        Ensure(
            got == ("InvalidRequest", "Session was created with ServerSideEncryption as AES256 but request header specifies SSE-KMS."),
            $"the SSE-KMS PutObject answered {S3Fidelity.Repr(got)}");

        var absent = await S3Fidelity.ClientError(() => S3Fidelity.HeadObject(data, bucket, name), accepted);
        Ensure(absent == ("404", "Not Found"), $"after the refused PutObject a HeadObject answered {S3Fidelity.Repr(absent)}");
        var listed = ((await data.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket })).S3Objects ?? []).Select(o => o.Key).ToList();
        Ensure(listed.Count == 0, $"after the refused PutObject the bucket lists {Py.Repr(listed)}");

        var stored = await data.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = name,
            InputStream = new MemoryStream(payload),
            ServerSideEncryptionMethod = ServerSideEncryptionMethod.AES256,
        });
        Ensure(stored.ServerSideEncryptionMethod?.Value == "AES256", $"the matching PutObject reported {Py.Repr(stored.ServerSideEncryptionMethod?.Value)}");
        using var read = await data.GetObjectAsync(bucket, name);
        Ensure((await S3Fidelity.ReadBody(read)).AsSpan().SequenceEqual(payload), "the stored object does not hold the bytes written");
        Ensure(read.ServerSideEncryptionMethod?.Value == "AES256", $"the stored object reads back as {Py.Repr(read.ServerSideEncryptionMethod?.Value)}");
        Ensure(read.ServerSideEncryptionKeyManagementServiceKeyId is null, "the stored object names a KMS key");
    }
}
