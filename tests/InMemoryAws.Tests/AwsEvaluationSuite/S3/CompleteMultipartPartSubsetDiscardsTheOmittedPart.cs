// Translated from behavioral/s3/check_complete_multipart_part_subset_discards_the_omitted_part.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Security.Cryptography;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.complete-multipart-part-subset-discards-the-omitted-part</summary>
[Category("AwsEvaluationSuite")]
public sealed class CompleteMultipartPartSubsetDiscardsTheOmittedPart
{
    private const string Check = "complete-multipart-part-subset-discards-the-omitted-part";
    private const int Mib = 1024 * 1024;

    /// <summary>
    /// Completing an upload with parts 1 and 3 of three uploaded builds the object from those two
    /// alone: part 2's bytes are in no part of the object and the upload's parts are gone.
    /// </summary>
    [Test]
    [DisplayName("s3.complete-multipart-part-subset-discards-the-omitted-part")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var first = S3Fidelity.Repeat('F', 5 * Mib);
        var omitted = S3Fidelity.Repeat('O', 5 * Mib);
        var last = S3Fidelity.Repeat('L', 4096);
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-mpu-subset-");
        const string key = "assembled/object.bin";

        var uploadId = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = key })).UploadId;
        var etags = new Dictionary<int, string>();
        foreach (var (number, body) in new[] { (1, first), (2, omitted), (3, last) })
        {
            etags[number] = await S3Fidelity.UploadPartETag(s3, bucket, key, uploadId, number, body);
        }

        var listed = (await S3Fidelity.ListedPartSizes(s3, bucket, key, uploadId)).Select(p => (p.PartNumber ?? 0, p.Size ?? 0)).ToList();
        Ensure(
            listed.SequenceEqual([(1, (long)first.Length), (2, (long)omitted.Length), (3, (long)last.Length)]),
            $"before completion ListParts showed {Py.Repr(listed)}");

        await S3Fidelity.Complete(s3, bucket, key, uploadId, S3Fidelity.Part(1, etags[1]), S3Fidelity.Part(3, etags[3]));
        var data = await S3Fidelity.GetBytes(s3, bucket, key);
        byte[] expected = [.. first, .. last];
        Ensure(data.Length == expected.Length, $"object is {data.Length} bytes, expected {expected.Length}");
        Ensure(
            SHA256.HashData(data).AsSpan().SequenceEqual(SHA256.HashData(expected)),
            $"object bytes differ from parts 1+3; omitted-part bytes present: {Py.Repr(data.AsSpan().IndexOf(omitted.AsSpan(0, 16)) >= 0)}");

        var head = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = key, PartNumber = 1 });
        Ensure(head.PartsCount == 2, $"object reports PartsCount {Py.Repr(head.PartsCount)}, expected 2");
        Ensure(head.ETag.EndsWith("-2\"", StringComparison.Ordinal), $"multipart ETag {Py.Repr(head.ETag)} does not name 2 parts");
        using var second = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key, PartNumber = 2 });
        var secondBytes = await S3Fidelity.ReadBody(second);
        Ensure(
            secondBytes.AsSpan().SequenceEqual(last),
            $"part 2 of the object is {secondBytes.Length} bytes starting {Py.Repr(secondBytes.Take(8).ToArray())}, expected the {last.Length} bytes uploaded as part 3");

        var refusal = await S3Fidelity.ClientError(
            () => s3.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = key, UploadId = uploadId }),
            "expected a refusal, the call succeeded");
        Ensure(refusal == ("NoSuchUpload", S3Fidelity.NoSuchUploadMessage), $"ListParts after completion answered {S3Fidelity.Repr(refusal)}");
        var pending = await S3Fidelity.OpenUploads(s3, bucket);
        Ensure(!pending.ContainsKey(uploadId), $"completed upload still listed among {pending.Count} upload(s)");
    }
}
