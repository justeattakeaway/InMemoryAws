// Translated from behavioral/s3/check_part_number_reads_of_a_sparsely_numbered_multipart_object.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Security.Cryptography;
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.part-number-reads-of-a-sparsely-numbered-multipart-object</summary>
[Category("AwsEvaluationSuite")]
public sealed class PartNumberReadsOfASparselyNumberedMultipartObject
{
    private const string Check = "part-number-reads-of-a-sparsely-numbered-multipart-object";
    private const int First = 5 * 1024 * 1024;
    private const int Second = 2049;
    private static readonly int[] Numbers = [3, 7];

    /// <summary>
    /// An object completed from parts numbered 3 and 7 serves them as parts 1 and 2, in order,
    /// through PartNumber reads, and the upload's own numbers past the part count are refused.
    /// </summary>
    [Test]
    [DisplayName("s3.part-number-reads-of-a-sparsely-numbered-multipart-object")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-sparseparts-");
        const string key = "sparse/parts.bin";

        var first = Enumerable.Range(0, First).Select(i => (byte)(((i * 13) + 5) % 256)).ToArray();
        var seven = Encoding.ASCII.GetBytes(Convert.ToHexStringLower(SHA256.HashData("seven"u8)));
        var second = Enumerable.Repeat(seven, 65).SelectMany(b => b).Take(Second).ToArray();
        const int total = First + Second;

        var uploadId = (await s3.InitiateMultipartUploadAsync(bucket, key)).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortQuietly(s3, bucket, key, uploadId));
        var parts = new List<PartETag>();
        foreach (var (number, chunk) in Numbers.Zip([first, second]))
        {
            var etag = (await s3.UploadPartAsync(new UploadPartRequest { BucketName = bucket, Key = key, UploadId = uploadId, PartNumber = number, InputStream = new MemoryStream(chunk) })).ETag;
            parts.Add(S3Fidelity.Part(number, etag));
        }

        await s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest { BucketName = bucket, Key = key, UploadId = uploadId, PartETags = parts });

        var head = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = key, PartNumber = 1 });
        Ensure(head.PartsCount == 2, $"HEAD of part 1 reported PartsCount {Py.Repr(head.PartsCount)}");
        Ensure(head.ContentLength == First, $"HEAD of part 1 reported {head.ContentLength} bytes, expected the part uploaded as {Numbers[0]} ({First})");

        using (var early = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key, PartNumber = 1 }))
        {
            Ensure((int)early.HttpStatusCode == 206, $"GET of part 1 answered {(int)early.HttpStatusCode}, expected 206");
            Ensure(early.ContentRange == $"bytes 0-{First - 1}/{total}", $"GET of part 1 had Content-Range {Py.Repr(early.ContentRange)}");
            Ensure(
                SHA256.HashData(await S3Fidelity.ReadBody(early)).AsSpan().SequenceEqual(SHA256.HashData(first)),
                $"GET of part 1 did not return the bytes uploaded as part {Numbers[0]}");
        }

        using (var wholeResponse = await s3.GetObjectAsync(bucket, key))
        {
            var whole = await S3Fidelity.ReadBody(wholeResponse);
            Ensure(
                whole.AsSpan().SequenceEqual([.. first, .. second]),
                $"the whole object ({whole.Length} bytes) is not the part uploaded as {Numbers[0]} followed by the part uploaded as {Numbers[1]}");
        }

        using (var late = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key, PartNumber = 2 }))
        {
            Ensure((int)late.HttpStatusCode == 206, $"GET of part 2 answered {(int)late.HttpStatusCode}, expected 206");
            Ensure(late.ContentRange == $"bytes {First}-{total - 1}/{total}", $"GET of part 2 had Content-Range {Py.Repr(late.ContentRange)}");
            Ensure((await S3Fidelity.ReadBody(late)).AsSpan().SequenceEqual(second), $"GET of part 2 did not return the bytes uploaded as part {Numbers[1]}");
        }

        foreach (var uploaded in Numbers)
        {
            var got = await S3Fidelity.ErrorPair(() => s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key, PartNumber = uploaded }));
            var want = ("InvalidPartNumber", "The requested partnumber is not satisfiable");
            Ensure(got == want, $"GET of part {uploaded}, past the object's two parts, gave {Py.Repr(got)}, expected {Py.Repr(want)}");
        }
    }
}
