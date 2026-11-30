// Translated from behavioral/s3/check_multipart_encryption_context_with_a_non_string_value_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text;
using System.Text.Json;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.multipart-encryption-context-with-a-non-string-value-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class MultipartEncryptionContextWithANonStringValueRejected
{
    // S3's refusal of an encryption-context header that is not a Base64 JSON string-to-string map.
    private const string NotAStringMap =
        "The header 'x-amz-server-side-encryption-context' shall be Base64-encoded UTF-8 "
        + "string holding JSON which represents a string-string map";

    /// <summary>
    /// CreateMultipartUpload refuses an SSE-KMS encryption context whose JSON maps a key to a
    /// number, opening no upload, while the same pair as a string is stored on the completed object.
    /// </summary>
    [Test]
    [DisplayName("s3.multipart-encryption-context-with-a-non-string-value-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        // kms:CreateKey only to name the key in S3 requests: the cloud models no KMS.
        var keyArn = S3Fidelity.KmsKeyArn(ctx);
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", "multipart-encryption-context", "sim2real-mpu-ctx-");

        // Legal neighbour: the same pair with its value as a JSON string.
        const string goodKey = "batch/string-valued.bin";
        var body = S3Fidelity.RepeatText("multipart payload under an encryption context\n", 128);
        var started = await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest
        {
            BucketName = bucket,
            Key = goodKey,
            ServerSideEncryptionMethod = ServerSideEncryptionMethod.AWSKMS,
            ServerSideEncryptionKeyManagementServiceKeyId = keyArn,
            ServerSideEncryptionKeyManagementServiceEncryptionContext = B64Json("{\"batch\": \"7\"}"),
        });
        var part = await S3Fidelity.UploadPartETag(s3, bucket, goodKey, started.UploadId, 1, body);
        await S3Fidelity.Complete(s3, bucket, goodKey, started.UploadId, S3Fidelity.Part(1, part));

        // HeadObjectOutput does not model the context; S3 returns it as a response header, read raw.
        var head = await s3.GetObjectMetadataAsync(bucket, goodKey);
        var raw = (await S3Fidelity.RawObject(ctx, HttpMethod.Head, bucket, goodKey)).Header("x-amz-server-side-encryption-context");
        Ensure(!string.IsNullOrEmpty(raw), "HeadObject of the completed object returned no encryption-context header");
        var stored = JsonDocument.Parse(Convert.FromBase64String(raw)).RootElement;
        var batch = stored.TryGetProperty("batch", out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        Ensure(batch == "7", $"the completed object carries encryption context {stored.GetRawText()}");
        Ensure(head.ServerSideEncryptionKeyManagementServiceKeyId == keyArn, "the completed object names a key other than the check's");
        var data = await S3Fidelity.GetBytes(s3, bucket, goodKey);
        Ensure(data.AsSpan().SequenceEqual(body), $"GetObject returned {data.Length} bytes, expected the {body.Length} uploaded");

        // The one change: the value is a JSON number. ArgumentName is read off the wire.
        const string badKey = "batch/number-valued.bin";
        var answer = await S3Fidelity.RawObjectWithBody(
            ctx,
            HttpMethod.Post,
            bucket,
            badKey,
            "uploads",
            null,
            new Dictionary<string, string>
            {
                ["x-amz-server-side-encryption"] = "aws:kms",
                ["x-amz-server-side-encryption-aws-kms-key-id"] = keyArn,
                ["x-amz-server-side-encryption-context"] = B64Json("{\"batch\": 7}"),
            });
        Ensure(answer.Error is not null, "the call was expected to be refused but opened an upload");
        var got = (answer.Member("Code"), answer.Member("Message"), answer.Member("ArgumentName"));
        var want = ("InvalidArgument", NotAStringMap, "x-amz-server-side-encryption-context");
        Ensure(got == want, $"a number-valued encryption context was refused with {Py.Repr(got)}, expected {Py.Repr(want)}");
        var opened = await S3Fidelity.OpenUploadIdsOnKey(s3, bucket, badKey);
        Ensure(opened.Count == 0, $"the refused CreateMultipartUpload left {opened.Count} upload(s) open");
        var listed = await S3CoreFidelity.ListAllKeys(s3, bucket, "batch/");
        listed.Sort(StringComparer.Ordinal);
        Ensure(listed.SequenceEqual([goodKey]), $"after the refusal the bucket lists {Py.Repr(listed)}, expected only {Py.Repr(goodKey)}");
    }

    private static string B64Json(string json) => Convert.ToBase64String(Encoding.UTF8.GetBytes(json));
}
