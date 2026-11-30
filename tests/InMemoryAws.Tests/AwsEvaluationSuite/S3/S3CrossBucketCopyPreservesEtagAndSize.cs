// Translated from behavioral/s3/check_s3_cross_bucket_copy_preserves_etag_and_size.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3BucketCompare;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-cross-bucket-copy-preserves-etag-and-size</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3CrossBucketCopyPreservesEtagAndSize
{
    /// <summary>
    /// CopyObject into a second, versioned bucket preserves the source's ETag and byte size under a
    /// new key, and mints its own version id distinct from the source's.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-cross-bucket-copy-preserves-etag-and-size")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        (string, string)[] tags = [("sim2real-behav", "true")];
        var b1 = await Bucket(ctx, "sim2real-scn-cpy1-", tags: tags);
        var b2 = await Bucket(ctx, "sim2real-scn-cpy2-", tags: tags);
        var src = await Put(s3, b1, Dir1 + Leaf, Body);

        var res = await s3.CopyObjectAsync(new CopyObjectRequest
        {
            SourceBucket = b1,
            SourceKey = Dir1 + Leaf,
            DestinationBucket = b2,
            DestinationKey = Dir2 + Leaf,
        });
        Ensure(
            res.ETag == src.ETag && src.ETag == S3Fidelity.Md5ETag(Body),
            $"the copy's ETag must equal the source's {Py.Repr(src.ETag)}; CopyObjectResult reports {Py.Repr(res.ETag)}");
        Ensure(
            !string.IsNullOrEmpty(res.VersionId) && res.VersionId != "null",
            $"the destination is versioned, so the copy must carry a real version id; got {Py.Repr(res.VersionId)}");
        Ensure(
            res.VersionId != src.VersionId,
            $"the copy is a new object version in another bucket, yet it reuses the source's id {Py.Repr(src.VersionId)}");

        var dst = Triples(await ListAll(s3, b2));
        Ensure(
            Py.Equal(dst, new[] { (Dir2 + Leaf, (long)Body.Length, src.ETag) }),
            $"the destination must list exactly the copied object; got {Py.Repr(dst)}");
        var got = await S3Fidelity.GetBytes(s3, b2, Dir2 + Leaf);
        Ensure(got.AsSpan().SequenceEqual(Body), $"the copied object's bytes are {Py.Repr(got)}, expected {Py.Repr(Body)}");
    }
}
