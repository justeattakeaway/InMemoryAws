// Translated from behavioral/s3/check_put_object_append_across_bucket_encryption_change_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-object-append-across-bucket-encryption-change-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutObjectAppendAcrossBucketEncryptionChangeRejected
{
    private static readonly (string?, int, string?) Mismatch = (
        "EncryptionTypeMismatch",
        400,
        "The existing object was created with a different encryption type. Subsequent write requests must include the appropriate encryption parameters in the request or while creating the session.");

    /// <summary>
    /// An append to a directory-bucket object is refused with EncryptionTypeMismatch when the
    /// session's default encryption differs from the object's, and leaves the object unchanged.
    /// </summary>
    [Test]
    [DisplayName("s3.put-object-append-across-bucket-encryption-change-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var control = ctx.S3Control;

        // The check creates a KMS key (kms:CreateKey) only to name it in S3 requests, which never reach
        // KMS here; a well-formed key ARN stands in for it.
        var keyArn = S3Fidelity.KmsKeyArn(ctx);

        var (bucket, _) = await S3Fidelity.CreateDirectoryBucket(
            ctx, control, FidelityContext.UniqueName("sim2real-behav-etm-"), S3Fidelity.AvailabilityZoneIds(ctx).Order(StringComparer.Ordinal), cleanup: false);
        ctx.OnCleanup(S3Fidelity.DeleteBucketTeardown(control, bucket));

        // Each client opens its own session, which carries the bucket default at its creation.
        var s3Session = ctx.S3;
        const string old = "log/before.txt";
        const string @new = "log/after.txt";
        var first = await s3Session.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = old, ContentBody = "alpha\n" });
        ctx.OnCleanup(() => FidelityContext.CaptureError(() => s3Session.DeleteObjectAsync(bucket, old)));
        Ensure(first.ServerSideEncryptionMethod?.Value == "AES256", $"the first object reported {Py.Repr(first.ServerSideEncryptionMethod?.Value)}");
        var grown = await S3Fidelity.Append(s3Session, bucket, old, "beta\n"u8.ToArray(), 6);
        Ensure(grown.Size == 11, $"the matching append reported size {Py.Repr(grown.Size)}");

        await S3Fidelity.PutKmsDefaultEncryption(control, bucket, keyArn);
        var kmsSession = ctx.S3Client(maxAttempts: 4);
        var made = await kmsSession.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = @new, ContentBody = "gamma\n" });
        ctx.OnCleanup(() => FidelityContext.CaptureError(() => kmsSession.DeleteObjectAsync(bucket, @new)));
        Ensure(
            (made.ServerSideEncryptionMethod?.Value, made.ServerSideEncryptionKeyManagementServiceKeyId) == ("aws:kms", keyArn),
            $"an object written after the switch reported {Py.Repr(made.ServerSideEncryptionMethod?.Value)} with "
            + (made.ServerSideEncryptionKeyManagementServiceKeyId == keyArn ? "the bucket key" : "another key"));
        await S3Fidelity.Append(kmsSession, bucket, @new, "delta\n"u8.ToArray(), 6);

        var got = await S3Fidelity.ErrorWithStatus(() => S3Fidelity.Append(kmsSession, bucket, old, "omega\n"u8.ToArray(), 11), "the append was expected to be refused");
        Ensure(got == Mismatch, $"appending under SSE-KMS to an SSE-S3 object gave {S3Fidelity.Repr(got)}");
        var head = await kmsSession.GetObjectMetadataAsync(bucket, old);
        Ensure(
            (head.ContentLength, head.ServerSideEncryptionMethod?.Value) == (11, "AES256"),
            $"the refused append changed the object: {head.ContentLength} bytes, {Py.Repr(head.ServerSideEncryptionMethod?.Value)}");

        // Back to SSE-S3: the identical append succeeds, and now the SSE-KMS object refuses one.
        await control.PutBucketEncryptionAsync(new PutBucketEncryptionRequest
        {
            BucketName = bucket,
            ServerSideEncryptionConfiguration = new ServerSideEncryptionConfiguration
            {
                ServerSideEncryptionRules =
                [
                    new ServerSideEncryptionRule
                    {
                        ServerSideEncryptionByDefault = new ServerSideEncryptionByDefault { ServerSideEncryptionAlgorithm = ServerSideEncryptionMethod.AES256 },
                        BucketKeyEnabled = true,
                    },
                ],
            },
        });
        var s3Again = ctx.S3Client(maxAttempts: 5);
        await S3Fidelity.Append(s3Again, bucket, old, "omega\n"u8.ToArray(), 11);
        var flipped = await S3Fidelity.ErrorWithStatus(() => S3Fidelity.Append(s3Again, bucket, @new, "omega\n"u8.ToArray(), 12), "the append was expected to be refused");
        Ensure(flipped == Mismatch, $"appending under SSE-S3 to an SSE-KMS object gave {S3Fidelity.Repr(flipped)}");

        var content = await S3Fidelity.GetBytes(s3Again, bucket, old);
        Ensure(content.SequenceEqual("alpha\nbeta\nomega\n"u8.ToArray()), $"the SSE-S3 object holds {Py.Repr(content)}");
        // An SSE-S3 session cannot read an SSE-KMS object, so the KMS session reads it.
        content = await S3Fidelity.GetBytes(kmsSession, bucket, @new);
        Ensure(content.SequenceEqual("gamma\ndelta\n"u8.ToArray()), $"the SSE-KMS object holds {Py.Repr(content)}");
    }
}
