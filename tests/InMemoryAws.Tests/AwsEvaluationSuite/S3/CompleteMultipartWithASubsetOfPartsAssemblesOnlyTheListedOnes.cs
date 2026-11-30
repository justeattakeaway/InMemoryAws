// Translated from behavioral/s3/check_complete_multipart_with_a_subset_of_parts_assembles_only_the_listed_ones.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.complete-multipart-with-a-subset-of-parts-assembles-only-the-listed-ones</summary>
[Category("AwsEvaluationSuite")]
public sealed class CompleteMultipartWithASubsetOfPartsAssemblesOnlyTheListedOnes
{
    private const string Check = "complete-multipart-with-a-subset-of-parts-assembles-only-the-listed-ones";
    private const int Mib = 1024 * 1024;

    /// <summary>
    /// Completing an upload with only parts 1 and 3 of three uploaded builds the object from those two
    /// alone: its bytes and its two-part ETag exclude part 2, and the upload with its parts is gone.
    /// </summary>
    [Test]
    [DisplayName("s3.complete-multipart-with-a-subset-of-parts-assembles-only-the-listed-ones")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-mpu-subset-");
        const string key = "assembled/report.dat";
        // Part 1 is not last in the completed object, so it must meet the 5 MiB part minimum.
        var bodies = new Dictionary<int, byte[]> { [1] = S3Fidelity.Repeat('A', 5 * Mib), [2] = S3Fidelity.Repeat('B', 4096), [3] = S3Fidelity.Repeat('C', 3000) };
        var uploadId = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = key })).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortUnlessGone(s3, bucket, key, uploadId));
        var etags = new Dictionary<int, string>();
        foreach (var (n, b) in bodies)
        {
            etags[n] = await S3Fidelity.UploadPartETag(s3, bucket, key, uploadId, n, b);
        }

        var listed = (await S3Fidelity.ListedParts(s3, bucket, key, uploadId)).Select(p => p.PartNumber ?? 0).Order().ToList();
        Ensure(listed.SequenceEqual([1, 2, 3]), $"all three uploaded parts must be listed before completion; got {Py.Repr(listed)}");

        var done = await S3Fidelity.Complete(s3, bucket, key, uploadId, S3Fidelity.Part(1, etags[1]), S3Fidelity.Part(3, etags[3]));
        byte[] want = [.. bodies[1], .. bodies[3]];
        var composite = S3Fidelity.Md5Hex([.. S3Fidelity.Md5(bodies[1]), .. S3Fidelity.Md5(bodies[3])]);
        var expectedEtag = $"\"{composite}-2\"";
        Ensure(
            done.ETag == expectedEtag,
            $"the completed ETag must be the MD5 of parts 1 and 3's MD5s with a -2 suffix, {Py.Repr(expectedEtag)}; got {Py.Repr(done.ETag)}");
        using var obj = await s3.GetObjectAsync(bucket, key);
        var data = await S3Fidelity.ReadBody(obj);
        Ensure(obj.ContentLength == want.Length, $"the object must be {want.Length} bytes (parts 1 and 3); ContentLength {obj.ContentLength}");
        Ensure(data.AsSpan().SequenceEqual(want), $"the object must be part 1 followed by part 3; read {data.Length} bytes");
        Ensure(data.AsSpan().IndexOf((byte)'B') < 0, "bytes of the unlisted part 2 must not appear in the object");
        Ensure(obj.ETag == expectedEtag, $"GetObject must report the completed ETag; got {Py.Repr(obj.ETag)}");
        var gone = await S3Fidelity.ErrorWithStatus(
            () => s3.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = key, UploadId = uploadId }),
            "the request was expected to fail but returned");
        Ensure(
            (gone.Code, gone.Message, gone.Status) == ("NoSuchUpload", S3Fidelity.NoSuchUploadMessage, 404),
            $"after completion the upload and its unlisted part must be gone (NoSuchUpload/404); got {S3Fidelity.Repr(gone)}");
    }
}
