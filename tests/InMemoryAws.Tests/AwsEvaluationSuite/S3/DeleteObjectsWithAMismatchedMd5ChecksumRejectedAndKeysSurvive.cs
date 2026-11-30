// Translated from behavioral/s3/check_delete_objects_with_a_mismatched_md5_checksum_rejected_and_keys_survive.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.delete-objects-with-a-mismatched-md5-checksum-rejected-and-keys-survive</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteObjectsWithAMismatchedMd5ChecksumRejectedAndKeysSurvive
{
    /// <summary>
    /// DeleteObjects validates an x-amz-checksum-md5 request checksum: the MD5 of the body deletes
    /// the keys, and an MD5 of other bytes is refused with BadDigest and deletes none of them.
    /// </summary>
    [Test]
    [DisplayName("s3.delete-objects-with-a-mismatched-md5-checksum-rejected-and-keys-survive")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        // The SDK computes no MD5, so the request carries a precalculated one in place of its CRC32.
        var md5OfBody = true;
        var s3 = ctx.S3ClientBeforeSign(request =>
        {
            if (!S3Fidelity.IsDeleteObjects(request))
            {
                return;
            }

            var body = S3Fidelity.RequestBody(request);
            foreach (var name in request.Headers.Keys.Where(h => h.StartsWith("x-amz-checksum-", StringComparison.OrdinalIgnoreCase)).ToList())
            {
                request.Headers.Remove(name);
            }

            byte[] signed = md5OfBody ? body : [.. body, .. "<!-- altered -->"u8];
            S3Fidelity.SetRequestHeader(request, "x-amz-sdk-checksum-algorithm", "MD5");
            S3Fidelity.SetRequestHeader(request, "x-amz-checksum-md5", Convert.ToBase64String(S3Fidelity.Md5(signed)));
        });
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-delmd5-");
        const string control = "batch/control.txt";
        string[] kept = ["batch/a.txt", "batch/b.txt"];
        foreach (var key in kept.Prepend(control))
        {
            await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = $"contents of {key}" });
        }

        var done = await S3Fidelity.DeleteKeys(s3, bucket, [control]);
        var deleted = (done.DeletedObjects ?? []).Select(d => d.Key).ToList();
        Ensure(deleted.SequenceEqual([control]), $"the control DeleteObjects with a matching MD5 deleted {Py.Repr(deleted)}, errors {S3Fidelity.DeleteErrorsRepr(done)}");
        Ensure(await HeadCode(s3, bucket, control) == "404", "the control key is still readable");

        md5OfBody = false;
        var (code, message) = await S3Fidelity.ErrorPair(
            () => s3.DeleteObjectsAsync(new DeleteObjectsRequest { BucketName = bucket, Objects = [.. kept.Select(k => new KeyVersion { Key = k })] }),
            "expected DeleteObjects to be refused, but it returned a response");
        Ensure(code == "BadDigest", $"DeleteObjects with an MD5 of other bytes answered {Py.Repr(code)}");
        Ensure(message == "The MD5 you specified did not match the calculated checksum.", $"the BadDigest refusal carried the message {Py.Repr(message)}");
        foreach (var key in kept)
        {
            Ensure(await HeadCode(s3, bucket, key) == "200", $"the refused DeleteObjects still removed {Py.Repr(key)}");
        }

        md5OfBody = true;
        done = await S3Fidelity.DeleteKeys(s3, bucket, kept);
        Ensure(S3Fidelity.DeletedKeys(done).SequenceEqual(kept), $"the identical batch with a matching MD5 deleted {Py.Repr(S3Fidelity.DeletedKeys(done))}, errors {S3Fidelity.DeleteErrorsRepr(done)}");
        foreach (var key in kept)
        {
            Ensure(await HeadCode(s3, bucket, key) == "404", $"{Py.Repr(key)} is still readable after deletion");
        }
    }

    private static async Task<string> HeadCode(IAmazonS3 s3, string bucket, string key)
    {
        var error = await FidelityContext.CaptureError(() => s3.GetObjectMetadataAsync(bucket, key));
        return error is null ? "200" : S3Fidelity.HeadError(error).Code;
    }
}
