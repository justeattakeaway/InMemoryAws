// Translated from behavioral/s3/check_s3_two_bucket_compare_derives_differing_prefixes_identical_content.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3BucketCompare;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-two-bucket-compare-derives-differing-prefixes-identical-content</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3TwoBucketCompareDerivesDifferingPrefixesIdenticalContent
{
    /// <summary>
    /// Two buckets compared by listing: the top-level folders differ, the size and content do not.
    /// Equal bytes in two buckets list equal Size and equal ETags (each the object's MD5).
    /// </summary>
    [Test]
    [DisplayName("s3.s3-two-bucket-compare-derives-differing-prefixes-identical-content")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var b1 = await Bucket(ctx, "sim2real-scn-cmp1-");
        var b2 = await Bucket(ctx, "sim2real-scn-cmp2-");
        await Put(s3, b1, Dir1 + Leaf, Body);
        await Put(s3, b2, Dir2 + Leaf, Body);

        var derived = new Dictionary<string, (string Dir, long Size, string ETag)>();
        foreach (var bucket in new[] { b1, b2 })
        {
            var contents = await ListAll(s3, bucket);

            // Cardinality FIRST: an empty listing would make every comparison below vacuous.
            Ensure(
                contents.Count == 1,
                $"{bucket} was seeded with exactly one object; ListObjectsV2 returned {Py.Repr(contents.Select(c => c.Key).ToList())}");
            var obj = contents[0];
            derived[bucket] = (obj.Key[..obj.Key.LastIndexOf('/')] + "/", obj.Size ?? 0, obj.ETag);
        }

        var (dir1, size1, etag1) = derived[b1];
        var (dir2, size2, etag2) = derived[b2];
        Ensure(
            (dir1, dir2) == (Dir1, Dir2),
            $"the folder derived from each listing must be the prefix written under; got {Py.Repr(dir1)} and {Py.Repr(dir2)}, expected {Py.Repr(Dir1)} and {Py.Repr(Dir2)}");
        Ensure(dir1 != dir2, $"the two buckets must report DIFFERENT structures, both read {Py.Repr(dir1)}");
        Ensure(
            size1 == size2 && size2 == Body.Length && Body.Length == 14,
            $"both objects hold the same {Body.Length} bytes; listings report sizes {Py.Repr(size1)} and {Py.Repr(size2)}");
        Ensure(etag1 == etag2, $"identical bytes in two buckets must list identical ETags; got {Py.Repr(etag1)} and {Py.Repr(etag2)}");
        Ensure(
            etag1 == S3Fidelity.Md5ETag(Body),
            $"a single-part SSE-S3 object's ETag is its quoted hex MD5 {Py.Repr(S3Fidelity.Md5ETag(Body))}; the listing reports {Py.Repr(etag1)}");

        // Content, not just metadata: the bytes read back are the bytes written, in both buckets.
        foreach (var (bucket, key) in new[] { (b1, Dir1 + Leaf), (b2, Dir2 + Leaf) })
        {
            var got = await S3Fidelity.GetBytes(s3, bucket, key);
            Ensure(got.AsSpan().SequenceEqual(Body), $"GetObject {bucket}/{key} returned {Py.Repr(got)}, expected {Py.Repr(Body)}");
        }
    }
}
