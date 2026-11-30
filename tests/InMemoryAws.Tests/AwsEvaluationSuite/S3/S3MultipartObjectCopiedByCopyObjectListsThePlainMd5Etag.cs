// Translated from behavioral/s3/check_s3_multipart_object_copied_by_copy_object_lists_the_plain_md5_etag.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-multipart-object-copied-by-copy-object-lists-the-plain-md5-etag</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3MultipartObjectCopiedByCopyObjectListsThePlainMd5Etag
{
    private const string Check = "s3-multipart-object-copied-by-copy-object-lists-the-plain-md5-etag";
    private const string SrcKey = "mydocuments/sample.txt";
    private const string DstKey = "yourdocuments/sample.txt";
    private static readonly byte[] Body = "Hello world!!."u8.ToArray();

    /// <summary>
    /// CopyObject of a one-part multipart object stores a single-part copy whose ETag is the plain MD5, not md5-of-md5s-1.
    ///
    /// Comparing buckets by ETag depends on this: a server-side copy rewrites the ETag while the bytes stay identical.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-multipart-object-copied-by-copy-object-lists-the-plain-md5-etag")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var srcBucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-mpc-src-");
        var dstBucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-mpc-dst-");
        var plain = $"\"{S3Fidelity.Md5Hex(Body)}\"";
        var composite = $"\"{S3Fidelity.Md5Hex(S3Fidelity.Md5(Body))}-1\"";

        var up = (await s3.InitiateMultipartUploadAsync(srcBucket, SrcKey)).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortQuietly(s3, srcBucket, SrcKey, up));
        var part = await s3.UploadPartAsync(new UploadPartRequest { BucketName = srcBucket, Key = SrcKey, UploadId = up, PartNumber = 1, InputStream = new MemoryStream(Body) });
        var done = await s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest { BucketName = srcBucket, Key = SrcKey, UploadId = up, PartETags = [S3Fidelity.Part(1, part.ETag)] });
        Ensure(done.ETag == composite, $"the source must be a multipart object with ETag {Py.Repr(composite)}; got {Py.Repr(done.ETag)}");

        var res = await s3.CopyObjectAsync(new CopyObjectRequest { SourceBucket = srcBucket, SourceKey = SrcKey, DestinationBucket = dstBucket, DestinationKey = DstKey });
        Ensure(
            res.ETag == plain,
            $"CopyObject writes a single-part object, so its ETag is the plain MD5 {Py.Repr(plain)}; CopyObjectResult reports {Py.Repr(res.ETag)}");

        var head = await s3.GetObjectMetadataAsync(dstBucket, DstKey);
        Ensure(
            (head.ETag, head.ContentLength) == (plain, Body.Length),
            $"HeadObject on the copy must report ETag {Py.Repr(plain)} and {Body.Length} bytes; got {Py.Repr(head.ETag)} and {Py.Repr(head.ContentLength)}");
        var listed = (await ListAll(s3, dstBucket)).Select(o => (o.Key, o.Size, o.ETag)).ToList();
        Ensure(
            listed is [var only] && only == (DstKey, Body.Length, plain),
            $"the destination must list the copy with the plain MD5 ETag; got {Py.Repr(listed)}");
        var source = (await ListAll(s3, srcBucket)).Select(o => (o.Key, o.Size, o.ETag)).ToList();
        Ensure(
            source is [var src] && src == (SrcKey, Body.Length, composite),
            $"the source must keep its multipart ETag after the copy; got {Py.Repr(source)}");
        using var got = await s3.GetObjectAsync(dstBucket, DstKey);
        var read = await S3Fidelity.ReadBody(got);
        Ensure(read.AsSpan().SequenceEqual(Body), $"the copy holds {Py.Repr(read)}, expected the source bytes {Py.Repr(Body)}");
    }

    /// <summary><c>_list_all</c>: every ListObjectsV2 Contents entry, paginated.</summary>
    private static async Task<List<S3Object>> ListAll(IAmazonS3 s3, string bucket)
    {
        var all = new List<S3Object>();
        string? token = null;
        do
        {
            var page = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, ContinuationToken = token });
            all.AddRange(page.S3Objects ?? []);
            token = page.IsTruncated == true ? page.NextContinuationToken : null;
        }
        while (token is not null);
        return all;
    }
}
