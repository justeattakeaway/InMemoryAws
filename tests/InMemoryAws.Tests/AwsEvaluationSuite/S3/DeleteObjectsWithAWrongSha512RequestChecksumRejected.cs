// Translated from behavioral/s3/check_delete_objects_with_a_wrong_sha512_request_checksum_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Security.Cryptography;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.delete-objects-with-a-wrong-sha512-request-checksum-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteObjectsWithAWrongSha512RequestChecksumRejected
{
    private const string Check = "delete-objects-with-a-wrong-sha512-request-checksum-rejected";
    private static readonly string[] AllKeys = ["queue/a.json", "queue/b.json", "queue/c.json"];

    /// <summary>
    /// DeleteObjects whose x-amz-checksum-sha512 is not the digest of its body is refused BadDigest
    /// and deletes nothing; the same request with its true SHA512 deletes every listed key.
    /// </summary>
    [Test]
    [DisplayName("s3.delete-objects-with-a-wrong-sha512-request-checksum-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var forge = false;
        var s3 = ctx.S3ClientBeforeSign(request =>
        {
            if (forge && S3Fidelity.IsDeleteObjects(request))
            {
                // _forge_sha512: an x-amz-checksum-sha512 that is the digest of other bytes.
                S3Fidelity.SetRequestHeader(request, "x-amz-checksum-sha512", Convert.ToBase64String(SHA512.HashData("some other request body"u8)));
            }
        });
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-delsha512-");
        foreach (var key in AllKeys)
        {
            await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = $"{{\"job\": \"{key}\"}}" });
        }

        var keys = await Keys(s3, bucket);
        Ensure(keys.SequenceEqual(AllKeys), $"before any delete the bucket held {Py.Repr(keys)}");
        var batch = AllKeys[..2];

        // The forged header applies to this one request only; the hook is off before the retry.
        forge = true;
        (string? Code, string? Message) got;
        try
        {
            got = await S3Fidelity.ErrorPair(
                () => s3.DeleteObjectsAsync(new DeleteObjectsRequest { BucketName = bucket, ChecksumAlgorithm = ChecksumAlgorithm.SHA512, Quiet = false, Objects = [.. batch.Select(k => new KeyVersion { Key = k })] }),
                "the call was expected to be refused but succeeded");
        }
        finally
        {
            forge = false;
        }

        (string?, string?) want = ("BadDigest", "The SHA512 you specified did not match the calculated checksum.");
        Ensure(got == want, $"DeleteObjects with a mismatched SHA512 was answered {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(want)}");
        keys = await Keys(s3, bucket);
        Ensure(keys.SequenceEqual(AllKeys), $"after the refused DeleteObjects the bucket held {Py.Repr(keys)}, expected {Py.Repr(AllKeys.ToList())}");

        var done = await S3Fidelity.DeleteKeys(s3, bucket, batch, ChecksumAlgorithm.SHA512);
        var deleted = S3Fidelity.DeletedKeys(done);
        Ensure(deleted.SequenceEqual(batch), $"DeleteObjects reported Deleted {Py.Repr(deleted)}, expected {Py.Repr(batch.ToList())}");
        Ensure((done.DeleteErrors ?? []).Count == 0, $"DeleteObjects reported Errors {S3Fidelity.DeleteErrorsRepr(done)}");
        keys = await Keys(s3, bucket);
        Ensure(keys.SequenceEqual(AllKeys[2..]), $"after DeleteObjects the bucket held {Py.Repr(keys)}, expected {Py.Repr(AllKeys[2..].ToList())}");
        var gone = await S3Fidelity.HeadErrorPair(() => s3.GetObjectMetadataAsync(bucket, AllKeys[0]), "the call was expected to be refused but succeeded");
        Ensure(gone == ("404", "Not Found"), $"HeadObject on a deleted key answered {S3Fidelity.Repr(gone)}");
    }

    private static async Task<List<string>> Keys(IAmazonS3 s3, string bucket) =>
        (await S3CoreFidelity.ListAllKeys(s3, bucket)).Order(StringComparer.Ordinal).ToList();
}
