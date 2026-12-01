// Translated from behavioral/s3/check_put_object_sse_s3_header_in_kms_session_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-object-sse-s3-header-in-kms-session-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutObjectSseS3HeaderInKmsSessionRejected
{
    /// <summary>Directory-bucket zones of us-west-2 per the guide's Endpoints table, as account-independent IDs.</summary>
    private static readonly string[] ZoneIds = ["usw2-az1", "usw2-az3", "usw2-az4"];

    private const string Mismatch = "Session was created with ServerSideEncryption as SSE-KMS but request header specifies AES256.";

    /// <summary>
    /// In a session that carries the bucket's SSE-KMS default, a PutObject naming AES256 is refused
    /// and writes nothing; the same request succeeds in a session created with SSE-S3.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_CreateSession.html
    /// </summary>
    [Test]
    [DisplayName("s3.put-object-sse-s3-header-in-kms-session-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        // The check creates a KMS key (kms:CreateKey) only to name it in S3 requests, which never reach
        // KMS here; a well-formed key ARN stands in.
        var buckets = ctx.S3Control;
        var s3 = ctx.S3;
        var keyArn = S3Fidelity.KmsKeyArn(ctx);

        var (bucket, _) = await S3Fidelity.CreateDirectoryBucket(ctx, buckets, FidelityContext.UniqueName("sim2real-kms-"), ZoneIds);
        await S3Fidelity.PutKmsDefaultEncryption(buckets, bucket, keyArn);

        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "control", ContentBody = "no header" });
        var control = await s3.GetObjectMetadataAsync(bucket, "control");
        Ensure(
            control.ServerSideEncryptionMethod?.Value == "aws:kms",
            $"a header-less write in the default session got {Py.Repr(control.ServerSideEncryptionMethod?.Value)}, expected aws:kms");

        var got = await S3Fidelity.ClientError(
            () => s3.PutObjectAsync(new PutObjectRequest
            {
                BucketName = bucket,
                Key = "contradicts-session",
                ContentBody = "aes header",
                ServerSideEncryptionMethod = ServerSideEncryptionMethod.AES256,
            }),
            "the request was expected to be refused but succeeded");
        Ensure(
            got == ("InvalidRequest", Mismatch),
            $"an AES256 header in an SSE-KMS session gave {S3Fidelity.Repr(got)}, expected ('InvalidRequest', {Py.Repr(Mismatch)})");
        Ensure(await Missing(s3, bucket, "contradicts-session"), "the refused PutObject left an object behind");

        // The same request, sent in a session whose own setting is SSE-S3 (a client of its own): the
        // SDK's session cache is swapped for one that signs with the session CreateSession opened when
        // asked for AES256, as the check's client asks for every session it opens.
        var chosen = await s3.CreateSessionAsync(new CreateSessionRequest { BucketName = bucket, ServerSideEncryption = ServerSideEncryptionMethod.AES256 });
        var (aes, _) = S3Fidelity.SessionClient(ctx, chosen);
        await aes.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = "contradicts-session",
            ContentBody = "aes header",
            ServerSideEncryptionMethod = ServerSideEncryptionMethod.AES256,
        });
        var stored = await s3.GetObjectMetadataAsync(bucket, "contradicts-session");
        Ensure(
            stored.ServerSideEncryptionMethod?.Value == "AES256",
            $"the accepted AES256 write is stored with {Py.Repr(stored.ServerSideEncryptionMethod?.Value)}");
    }

    /// <summary><c>_missing(s3, bucket, key)</c>: HeadObject answers 404.</summary>
    private static async Task<bool> Missing(IAmazonS3 s3, string bucket, string key)
    {
        var error = await FidelityContext.CaptureError(() => s3.GetObjectMetadataAsync(bucket, key));
        if (error is null)
        {
            return false;
        }

        if (S3Fidelity.Botocore(error).Code == "404")
        {
            return true;
        }

        throw error.Exception;
    }
}
