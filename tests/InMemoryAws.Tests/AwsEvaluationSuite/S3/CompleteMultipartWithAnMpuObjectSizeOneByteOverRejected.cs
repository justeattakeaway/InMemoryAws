// Translated from behavioral/s3/check_complete_multipart_with_an_mpu_object_size_one_byte_over_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Security.Cryptography;
using System.Text;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.complete-multipart-with-an-mpu-object-size-one-byte-over-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CompleteMultipartWithAnMpuObjectSizeOneByteOverRejected
{
    private const string Check = "complete-multipart-with-an-mpu-object-size-one-byte-over-rejected";
    private const int First = 5 * 1024 * 1024;
    private const int Second = 1537;

    /// <summary>
    /// Completing an upload with a declared MpuObjectSize one byte above its parts' total is
    /// refused, no object appears and the upload stays open; the exact total then completes it.
    /// </summary>
    [Test]
    [DisplayName("s3.complete-multipart-with-an-mpu-object-size-one-byte-over-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-mpusize-");
        const string key = "declared/size.bin";
        var first = new byte[First];
        for (var i = 0; i < first.Length; i++)
        {
            first[i] = (byte)((i * 7) % 251);
        }

        var digest = SHA256.HashData(Encoding.UTF8.GetBytes("tail"));
        byte[] second = [.. Enumerable.Repeat(digest, Second / 32).SelectMany(d => d), .. S3Fidelity.Repeat('x', Second % 32)];
        var total = First + Second;
        Ensure(second.Length == Second, $"second part is {second.Length} bytes, expected {Second}");

        var uploadId = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = key })).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortUnlessGone(s3, bucket, key, uploadId));
        var parts = new List<PartETag>();
        foreach (var (number, chunk) in new[] { (1, first), (2, second) })
        {
            parts.Add(S3Fidelity.Part(number, await S3Fidelity.UploadPartETag(s3, bucket, key, uploadId, number, chunk)));
        }

        Task<CompleteMultipartUploadResponse> CompleteDeclaring(long size) => s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest
        {
            BucketName = bucket,
            Key = key,
            UploadId = uploadId,
            PartETags = [.. parts],
            MpuObjectSize = size,
        });

        var got = await S3Fidelity.ClientError(() => CompleteDeclaring(total + 1), "expected a refusal, but the call succeeded");
        (string?, string?) want = ("InvalidRequest", $"The provided 'x-amz-mp-object-size' header value {total + 1} does not match what was computed: {total}");
        Ensure(got == want, $"a declared size one byte over the parts' total gave {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(want)}");
        var missing = await S3Fidelity.ClientError(() => s3.GetObjectMetadataAsync(bucket, key), "expected a refusal, but the call succeeded");
        Ensure(missing == ("404", "Not Found"), $"HeadObject after the refused completion gave {S3Fidelity.Repr(missing)}, expected ('404', 'Not Found')");
        var sizes = (await S3Fidelity.ListedPartSizes(s3, bucket, key, uploadId)).Select(p => (p.PartNumber, p.Size)).ToList();
        Ensure(
            sizes.SequenceEqual([((int?)1, (long?)First), (2, Second)]),
            $"the refused completion must leave both parts in the open upload; ListParts shows {Py.Repr(sizes)}");

        var done = await CompleteDeclaring(total);
        Ensure(done.Key == key, $"completion with the exact size answered key {Py.Repr(done.Key)}");
        var head = await s3.GetObjectMetadataAsync(bucket, key);
        Ensure(head.ContentLength == total, $"the completed object is {head.ContentLength} bytes, expected {total}");
        var body = await S3Fidelity.GetBytes(s3, bucket, key);
        Ensure(
            SHA256.HashData(body).AsSpan().SequenceEqual(SHA256.HashData([.. first, .. second])),
            $"the completed object's bytes are not the two parts in order ({body.Length} bytes read)");
        var gone = await S3Fidelity.ClientError(
            () => s3.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = key, UploadId = uploadId }),
            "expected a refusal, but the call succeeded");
        (string?, string?) noUpload = ("NoSuchUpload", S3Fidelity.NoSuchUploadMessage);
        Ensure(gone == noUpload, $"ListParts on the completed upload gave {S3Fidelity.Repr(gone)}, expected {S3Fidelity.Repr(noUpload)}");
    }
}
