// Translated from behavioral/s3/check_dsse_kms_put_with_customer_key_id_encrypts_under_that_key.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.dsse-kms-put-with-customer-key-id-encrypts-under-that-key</summary>
[Category("AwsEvaluationSuite")]
public sealed class DsseKmsPutWithCustomerKeyIdEncryptsUnderThatKey
{
    private const string Dsse = "aws:kms:dsse";

    /// <summary>
    /// A DSSE-KMS PutObject naming a customer managed key by key id stores the object under that key.
    ///
    /// Two objects written under two different keys each report their own key ARN on write, head and read.
    /// </summary>
    [Test]
    [DisplayName("s3.dsse-kms-put-with-customer-key-id-encrypts-under-that-key")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        // kms:CreateKey only names keys for S3 here: the cloud models no KMS, so well-formed keys stand
        // in for them, named by their bare key ids as the check names them.
        var first = DsseKmsKeyIdWithoutEncryptionHeaderRejected.CustomerKey(ctx);
        var second = DsseKmsKeyIdWithoutEncryptionHeaderRejected.CustomerKey(ctx);
        Ensure(first.KeyId != second.KeyId, "two CreateKey calls returned the same key id");

        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-dsse-");
        await S3Fidelity.TagBucket(s3, bucket, "dsse-kms-put-with-customer-key-id-encrypts-under-that-key");
        var payloads = new (string Key, (string KeyId, string Arn) Meta, byte[] Body)[]
        {
            ("first.bin", first, Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("dual-layer payload one\n", 64)))),
            ("second.bin", second, Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("dual-layer payload two\n", 96)))),
        };

        foreach (var (key, meta, body) in payloads)
        {
            var put = await s3.PutObjectAsync(new PutObjectRequest
            {
                BucketName = bucket,
                Key = key,
                InputStream = new MemoryStream(body),
                ServerSideEncryptionMethod = new ServerSideEncryptionMethod(Dsse),
                ServerSideEncryptionKeyManagementServiceKeyId = meta.KeyId,
            });
            Ensure(
                put.ServerSideEncryptionMethod?.Value == Dsse && put.ServerSideEncryptionKeyManagementServiceKeyId == meta.Arn,
                $"PutObject {Py.Repr(key)} under a key id must answer ({Py.Repr(Dsse)}, the key's ARN); got algorithm {Py.Repr(put.ServerSideEncryptionMethod?.Value)}, ARN matches {put.ServerSideEncryptionKeyManagementServiceKeyId == meta.Arn}");
        }

        foreach (var (key, meta, body) in payloads)
        {
            var head = await s3.GetObjectMetadataAsync(bucket, key);
            Ensure(
                head.ServerSideEncryptionMethod?.Value == Dsse && head.ServerSideEncryptionKeyManagementServiceKeyId == meta.Arn && head.ContentLength == body.Length,
                $"HeadObject {Py.Repr(key)} must report {Py.Repr(Dsse)}, its own key ARN and {body.Length} bytes; got algorithm {Py.Repr(head.ServerSideEncryptionMethod?.Value)}, ARN matches {head.ServerSideEncryptionKeyManagementServiceKeyId == meta.Arn}, length {Py.Repr(head.ContentLength)}");
            using var got = await s3.GetObjectAsync(bucket, key);
            var data = await S3Fidelity.ReadBody(got);
            Ensure(data.SequenceEqual(body), $"GetObject {Py.Repr(key)} returned {data.Length} bytes that differ from the {body.Length} written");
            Ensure(
                got.ServerSideEncryptionMethod?.Value == Dsse && got.ServerSideEncryptionKeyManagementServiceKeyId == meta.Arn,
                $"GetObject {Py.Repr(key)} must carry {Py.Repr(Dsse)} and its own key ARN; got {Py.Repr(got.ServerSideEncryptionMethod?.Value)}, ARN matches {got.ServerSideEncryptionKeyManagementServiceKeyId == meta.Arn}");
        }
    }
}
