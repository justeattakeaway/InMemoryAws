// Translated from behavioral/s3/check_complete_multipart_with_a_subset_of_parts_discards_the_unlisted_part.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Security.Cryptography;
using System.Text;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.complete-multipart-with-a-subset-of-parts-discards-the-unlisted-part</summary>
[Category("AwsEvaluationSuite")]
public sealed class CompleteMultipartWithASubsetOfPartsDiscardsTheUnlistedPart
{
    private const string Check = "complete-multipart-with-a-subset-of-parts-discards-the-unlisted-part";
    private const int Head = 5 * 1024 * 1024;
    private const int Middle = 777;
    private const int Tail = 1201;

    /// <summary>
    /// Completing an upload with parts 1 and 3 of the three it holds builds the object from
    /// those two alone: part 2's bytes appear nowhere in it and the upload no longer lists.
    /// </summary>
    [Test]
    [DisplayName("s3.complete-multipart-with-a-subset-of-parts-discards-the-unlisted-part")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-subsetmpu-");
        const string key = "subset/assembled.bin";
        var headPart = new byte[Head];
        for (var i = 0; i < headPart.Length; i++)
        {
            headPart[i] = (byte)(((i * 31) + 3) % 256);
        }

        var middle = S3Fidelity.RepeatText("MIDDLE-PART-NOT-LISTED|", 40)[..Middle];
        var tail = S3Fidelity.RepeatText(S3Fidelity.Sha256Hex(Encoding.UTF8.GetBytes("tail-part")), 20)[..Tail];
        var uploadId = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = key })).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortUnlessGone(s3, bucket, key, uploadId));
        var etags = new Dictionary<int, string>();
        foreach (var (number, chunk) in new[] { (1, headPart), (2, middle), (3, tail) })
        {
            etags[number] = await S3Fidelity.UploadPartETag(s3, bucket, key, uploadId, number, chunk);
        }

        var held = (await S3Fidelity.ListedParts(s3, bucket, key, uploadId)).Select(p => p.PartNumber ?? 0).ToList();
        Ensure(held.SequenceEqual([1, 2, 3]), $"the open upload lists parts {Py.Repr(held)}, expected [1, 2, 3]");

        await S3Fidelity.Complete(s3, bucket, key, uploadId, S3Fidelity.Part(1, etags[1]), S3Fidelity.Part(3, etags[3]));
        using (var obj = await s3.GetObjectAsync(bucket, key))
        {
            var body = await S3Fidelity.ReadBody(obj);
            Ensure(obj.ContentLength == Head + Tail, $"the object is {obj.ContentLength} bytes, expected parts 1 and 3 only ({Head + Tail})");
            Ensure(body.AsSpan().SequenceEqual([.. headPart, .. tail]), $"the object's {body.Length} bytes are not part 1 followed by part 3");
            Ensure(body.AsSpan().IndexOf(middle.AsSpan(0, 23)) < 0, "the unlisted part 2's bytes appear in the completed object");
        }

        var parts = (await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = key, PartNumber = 1 })).PartsCount;
        Ensure(parts == 2, $"the completed object reports PartsCount {Py.Repr(parts)}, expected 2");
        var openIds = await S3Fidelity.OpenUploads(s3, bucket, key);
        Ensure(!openIds.ContainsKey(uploadId), $"the completed upload still lists among {openIds.Count} open upload(s) under the key");
    }
}
