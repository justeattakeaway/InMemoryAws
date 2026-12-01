// Translated from behavioral/s3/check_delete_objects_sha256_body_mismatch_rejected_and_deletes_nothing.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Security.Cryptography;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.delete-objects-sha256-body-mismatch-rejected-and-deletes-nothing</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteObjectsSha256BodyMismatchRejectedAndDeletesNothing
{
    private const string Check = "delete-objects-sha256-body-mismatch-rejected-and-deletes-nothing";
    private const string Header = "x-amz-checksum-sha256";

    /// <summary>A well-formed SHA-256 that belongs to other bytes than any request body this check sends.</summary>
    private static readonly string ForeignDigest = Convert.ToBase64String(SHA256.HashData("not the multi-object delete body"u8));

    /// <summary>
    /// DeleteObjects whose x-amz-checksum-sha256 does not match its XML body is refused with
    /// BadDigest and deletes no key; the same request with the true body SHA256 deletes them all.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_DeleteObjects.html
    /// </summary>
    [Test]
    [DisplayName("s3.delete-objects-sha256-body-mismatch-rejected-and-deletes-nothing")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var swap = false;
        var swapped = new List<string?>();
        var s3 = ctx.S3ClientBeforeSign(request =>
        {
            // _swap_digest, registered on before-sign.s3.DeleteObjects for the refused call only.
            if (swap && S3Fidelity.IsDeleteObjects(request))
            {
                var sent = S3Fidelity.RequestHeader(request, Header);
                swapped.Add(sent);
                if (sent is not null)
                {
                    S3Fidelity.SetRequestHeader(request, Header, ForeignDigest);
                }
            }
        });
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-delsha-");
        string[] keys = ["batch/alpha.txt", "batch/bravo.txt", "batch/charlie.txt", "probe/warmup.txt"];
        foreach (var key in keys)
        {
            await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = $"contents of {key}" });
        }

        // Positive control: the SDK's own body SHA256 is accepted and the key goes away.
        var warm = await S3Fidelity.DeleteKeys(s3, bucket, ["probe/warmup.txt"], ChecksumAlgorithm.SHA256);
        var warmed = (warm.DeletedObjects ?? []).Select(d => d.Key).ToList();
        Ensure(warmed.SequenceEqual(["probe/warmup.txt"]), $"the control DeleteObjects reported Deleted {Py.Repr(warmed)}, Errors {S3Fidelity.DeleteErrorsRepr(warm)}");
        Ensure(!(await Present(s3, bucket)).Contains("probe/warmup.txt"), "the control delete left its key behind");

        var batch = keys[..3];
        swap = true;
        AwsError error;
        try
        {
            error = await S3Fidelity.ExpectError(
                () => s3.DeleteObjectsAsync(new DeleteObjectsRequest { BucketName = bucket, ChecksumAlgorithm = ChecksumAlgorithm.SHA256, Objects = [.. batch.Select(k => new KeyVersion { Key = k })] }),
                "DeleteObjects with a mismatched body SHA256 was accepted");
        }
        finally
        {
            swap = false;
        }

        Ensure(swapped.Count > 0 && swapped[^1] is { } last && last != ForeignDigest, $"the request carried no SDK-computed {Header} to replace: {Py.Repr(swapped)}");
        var got = ((int)error.StatusCode, error.Code, error.Message);
        Ensure(got == (400, "BadDigest", "The SHA256 you specified did not match the calculated checksum."),
            $"a mismatched body SHA256 was answered ({got.Item1}, {Py.Repr(got.Code)}, {Py.Repr(got.Message)})");
        var survivors = await Present(s3, bucket);
        Ensure(survivors.SetEquals(batch), $"after the refused delete the bucket holds {Py.Repr(survivors.Order(StringComparer.Ordinal).ToList())}, expected {Py.Repr(batch.ToList())}");

        var done = await S3Fidelity.DeleteKeys(s3, bucket, batch, ChecksumAlgorithm.SHA256);
        var deleted = S3Fidelity.DeletedKeys(done);
        Ensure(deleted.SequenceEqual(batch.Order(StringComparer.Ordinal)) && (done.DeleteErrors ?? []).Count == 0,
            $"the corrected DeleteObjects reported Deleted {Py.Repr(deleted)}, Errors {S3Fidelity.DeleteErrorsRepr(done)}");
        var remaining = await Present(s3, bucket);
        Ensure(remaining.Count == 0, $"after the corrected delete the bucket still lists {Py.Repr(remaining.Order(StringComparer.Ordinal).ToList())}");
    }

    /// <summary><c>_keys_present(s3, bucket)</c>.</summary>
    private static async Task<HashSet<string>> Present(IAmazonS3 s3, string bucket) =>
        new(await S3CoreFidelity.ListAllKeys(s3, bucket), StringComparer.Ordinal);
}
