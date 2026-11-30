// Translated from behavioral/s3/check_delete_objects_wrong_crc64nvme_body_checksum_rejected_and_keys_survive.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.delete-objects-wrong-crc64nvme-body-checksum-rejected-and-keys-survive</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteObjectsWrongCrc64nvmeBodyChecksumRejectedAndKeysSurvive
{
    private const string Check = "delete-objects-wrong-crc64nvme-body-checksum-rejected-and-keys-survive";
    private static readonly string[] Keys = ["ledger/alpha.txt", "ledger/beta.txt"];

    /// <summary>
    /// A DeleteObjects body whose x-amz-checksum-crc64nvme does not match it is refused with
    /// BadDigest and deletes nothing; the same request with the matching digest deletes both keys.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_DeleteObjects.html
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/checking-object-integrity.html
    /// </summary>
    [Test]
    [DisplayName("s3.delete-objects-wrong-crc64nvme-body-checksum-rejected-and-keys-survive")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        bool? spoil = null;
        string? sent = null;
        // _delete_with_digest's inject, on before-call.s3.DeleteObjects for one request: a CRC64NVME
        // computed here over the serialized body (plus one byte when spoiled).
        var s3 = ctx.S3ClientBeforeSign(request =>
        {
            if (spoil is { } spoiled && S3Fidelity.IsDeleteObjects(request))
            {
                var body = S3Fidelity.RequestBody(request);
                sent = S3Fidelity.Crc64NvmeB64(spoiled ? [.. body, (byte)'!'] : body);
                S3Fidelity.SetRequestHeader(request, "x-amz-checksum-crc64nvme", sent);
            }
        });
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-dobj-crc64-");
        foreach (var key in Keys)
        {
            await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = $"entry {key}" });
        }

        var error = await S3Fidelity.ExpectError(() => DeleteWithDigest(s3, bucket, true, v => spoil = v), "the call was expected to be refused but returned a response");
        Ensure((error.Code, error.Message) == ("BadDigest", "The CRC64NVME you specified did not match the calculated checksum."),
            $"a mismatched CRC64NVME on the DeleteObjects body gave {S3Fidelity.Repr((error.Code, error.Message))}");
        Ensure((int)error.StatusCode == 400, $"BadDigest came back with HTTP {(int)error.StatusCode}, expected 400");
        foreach (var key in Keys)
        {
            var body = await S3Fidelity.GetBytes(s3, bucket, key);
            Ensure(body.SequenceEqual(Encoding.UTF8.GetBytes($"entry {key}")), $"after the refused delete {Py.Repr(key)} reads {Py.Repr(body)}; the refused request must delete nothing");
        }

        var resp = await DeleteWithDigest(s3, bucket, false, v => spoil = v);
        var digest = sent!;
        Ensure(Convert.FromBase64String(digest).Length == 8, $"the CRC64NVME sent decodes to {Py.Repr(digest)}, not 8 bytes");
        var deleted = S3Fidelity.DeletedKeys(resp);
        Ensure(deleted.SequenceEqual(Keys.Order(StringComparer.Ordinal)), $"the matching digest deleted {Py.Repr(deleted)}, expected {Py.Repr(Keys.Order(StringComparer.Ordinal).ToList())}");
        Ensure((resp.DeleteErrors ?? []).Count == 0, $"the matching digest reported per-key errors {S3Fidelity.DeleteErrorsRepr(resp)}");
        var left = await S3CoreFidelity.ListAllKeys(s3, bucket);
        Ensure(left.Count == 0, $"the bucket still lists {Py.Repr(left)} after the accepted delete");
        foreach (var key in Keys)
        {
            var head = await S3Fidelity.ExpectError(() => s3.GetObjectMetadataAsync(bucket, key), "the call was expected to be refused but returned a response");
            Ensure((int)head.StatusCode == 404, $"HeadObject on deleted {Py.Repr(key)} gave HTTP {(int)head.StatusCode} ({Py.Repr(S3Fidelity.HeadError(head).Code)}), expected 404");
        }
    }

    /// <summary>
    /// <c>_delete_with_digest(s3, bucket, spoil)</c>: DeleteObjects for both keys with the hook on
    /// for this one request. A refusal raises (the .NET SDK raises per-key errors too, unlike boto3,
    /// so the answer is read through <see cref="S3Fidelity.DeleteKeys(IAmazonS3, string, IEnumerable{string}, ChecksumAlgorithm?, bool)"/>).
    /// </summary>
    private static async Task<DeleteObjectsResponse> DeleteWithDigest(IAmazonS3 s3, string bucket, bool spoil, Action<bool?> hook)
    {
        hook(spoil);
        try
        {
            return await S3Fidelity.DeleteKeys(s3, bucket, Keys, ChecksumAlgorithm.CRC64NVME);
        }
        finally
        {
            hook(null);
        }
    }
}
