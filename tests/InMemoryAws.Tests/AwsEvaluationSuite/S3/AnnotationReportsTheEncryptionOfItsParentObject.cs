// Translated from behavioral/s3/check_annotation_reports_the_encryption_of_its_parent_object.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.annotation-reports-the-encryption-of-its-parent-object</summary>
[Category("AwsEvaluationSuite")]
public sealed class AnnotationReportsTheEncryptionOfItsParentObject
{
    /// <summary>
    /// An annotation takes its parent object's server-side encryption: one on an SSE-KMS object
    /// reports aws:kms and one on an object stored with the SSE-S3 default reports AES256.
    /// </summary>
    [Test]
    [DisplayName("s3.annotation-reports-the-encryption-of-its-parent-object")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-annenc-");

        // No key id: the object is encrypted under the AWS managed key for S3.
        await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = "vault/kms.txt",
            ContentBody = "sealed",
            ServerSideEncryptionMethod = ServerSideEncryptionMethod.AWSKMS,
        });
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "vault/default.txt", ContentBody = "plain default" });

        var expected = new Dictionary<string, string> { ["vault/kms.txt"] = "aws:kms", ["vault/default.txt"] = "AES256" };
        foreach (var (key, sse) in expected)
        {
            var head = (await s3.GetObjectMetadataAsync(bucket, key)).ServerSideEncryptionMethod?.Value;
            Ensure(head == sse, $"object {Py.Repr(key)} is stored with {Py.Repr(head)}, expected {Py.Repr(sse)}");

            var payload = System.Text.Encoding.UTF8.GetBytes($"held: {key}");
            var put = await S3Fidelity.PutAnnotation(s3, bucket, key, "custody", payload);
            Ensure(
                put.ServerSideEncryption?.Value == sse,
                $"PutObjectAnnotation on {Py.Repr(key)} reported {Py.Repr(put.ServerSideEncryption?.Value)}, expected the parent's {Py.Repr(sse)}");

            var (body, got) = await S3Fidelity.ReadAnnotation(s3, bucket, key, "custody");
            Ensure(body.SequenceEqual(payload), $"annotation on {Py.Repr(key)} returned {Py.Repr(body)}");
            Ensure(
                got.ServerSideEncryption?.Value == sse,
                $"GetObjectAnnotation on {Py.Repr(key)} reported {Py.Repr(got.ServerSideEncryption?.Value)}, expected the parent's {Py.Repr(sse)}");
        }
    }
}
