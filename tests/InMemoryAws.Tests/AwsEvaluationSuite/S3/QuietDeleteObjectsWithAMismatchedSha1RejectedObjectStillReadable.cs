// Translated from behavioral/s3/check_quiet_delete_objects_with_a_mismatched_sha1_rejected_object_still_readable.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.quiet-delete-objects-with-a-mismatched-sha1-rejected-object-still-readable</summary>
[Category("AwsEvaluationSuite")]
public sealed class QuietDeleteObjectsWithAMismatchedSha1RejectedObjectStillReadable
{
    private const string Check = "quiet-delete-objects-with-a-mismatched-sha1-rejected-object-still-readable";
    private const string Key = "reports/2020/q1.csv";
    private static readonly byte[] Payload = "region,units\nnorth,12\nsouth,7\n"u8.ToArray();

    /// <summary>
    /// A quiet DeleteObjects whose x-amz-checksum-sha1 is a well-formed SHA-1 of other bytes is
    /// refused with BadDigest and the object stays readable; with its own SHA-1 the key is removed.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_DeleteObjects.html
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/checking-object-integrity-upload.html
    /// </summary>
    [Test]
    [DisplayName("s3.quiet-delete-objects-with-a-mismatched-sha1-rejected-object-still-readable")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        Func<byte[], string>? mangle = null;
        var deleter = ctx.S3ClientBeforeSign(request =>
        {
            if (mangle is not null && S3Fidelity.IsDeleteObjects(request))
            {
                // put_digest: x-amz-checksum-sha1 is mangle(serialized body).
                S3Fidelity.SetRequestHeader(request, "x-amz-checksum-sha1", mangle(S3Fidelity.RequestBody(request)));
            }
        });
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-qdel-sha1-");
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, InputStream = new MemoryStream(Payload) });

        var refused = await S3Fidelity.ExpectError(() => QuietDelete(deleter, bucket, body => S3Fidelity.Sha1B64(body[..^1])), "expected a refusal, the call returned");
        var (code, message, status) = (refused.Code, refused.Message, (int)refused.StatusCode);
        (string?, string?) want = ("BadDigest", "The SHA1 you specified did not match the calculated checksum.");
        Ensure((code, message) == want, $"a SHA-1 of the body minus its last byte gave {S3Fidelity.Repr((code, message))}");
        Ensure(status == 400, $"BadDigest came back with HTTP {status}, expected 400");

        var survivor = await S3Fidelity.GetBytes(s3, bucket, Key);
        Ensure(survivor.AsSpan().SequenceEqual(Payload), $"after the refusal the object reads {Py.Repr(survivor)}, want {Py.Repr(Payload)}");

        var accepted = await QuietDelete(deleter, bucket, S3Fidelity.Sha1B64);

        // Quiet mode reports only failures, so a clean delete names no key at all.
        Ensure((accepted.DeletedObjects ?? []).Count == 0, $"quiet mode still listed {Py.Repr(S3Fidelity.DeletedKeys(accepted))}");
        Ensure((accepted.DeleteErrors ?? []).Count == 0, $"the matching SHA-1 reported errors {S3Fidelity.DeleteErrorsRepr(accepted)}");

        var gone = await S3Fidelity.ExpectError(() => s3.GetObjectAsync(bucket, Key), "expected a refusal, the call returned");
        Ensure(
            (gone.Code, gone.Message) == ("NoSuchKey", "The specified key does not exist."),
            $"GetObject after the accepted quiet delete gave {S3Fidelity.Repr((gone.Code, gone.Message))}");
        Ensure((int)gone.StatusCode == 404, $"NoSuchKey came back with HTTP {(int)gone.StatusCode}, expected 404");

        // _quiet_delete(s3, bucket, mangle): the hook applies to this one request only.
        async Task<DeleteObjectsResponse> QuietDelete(IAmazonS3 client, string name, Func<byte[], string> digest)
        {
            mangle = digest;
            try
            {
                return await S3Fidelity.DeleteKeys(client, name, new[] { Key }, ChecksumAlgorithm.SHA1, quiet: true);
            }
            finally
            {
                mangle = null;
            }
        }
    }
}
