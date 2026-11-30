// Translated from behavioral/s3/check_s3_two_bucket_compare_surfaces_differing_structure_and_size.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3BucketCompare;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-two-bucket-compare-surfaces-differing-structure-and-size</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3TwoBucketCompareSurfacesDifferingStructureAndSize
{
    private const string Check = "s3-two-bucket-compare-surfaces-differing-structure-and-size";

    /// <summary>
    /// Comparing two buckets' delimiter listings surfaces a folder one bucket has and the other
    /// lacks, and a size mismatch under the one folder name both buckets share.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-two-bucket-compare-surfaces-differing-structure-and-size")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var small = "Hello world!!."u8.ToArray();
        var large = "a longer body than the other bucket holds"u8.ToArray();
        (string, string)[] tags = [("sim2real", Check)];
        var b1 = await Bucket(ctx, "sim2real-scn-cmp1-", tags: tags);
        var b2 = await Bucket(ctx, "sim2real-scn-cmp2-", tags: tags);
        await Put(s3, b1, Dir1 + Leaf, small);
        await Put(s3, b2, Dir1 + Leaf, large);
        await Put(s3, b2, Dir2 + Leaf, small);

        var root1 = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = b1, Delimiter = "/" });
        var prefixes1 = root1.CommonPrefixes ?? [];
        Ensure(Py.Equal(prefixes1, new[] { Dir1 }), $"bucket 1 holds only {Py.Repr(Dir1)}; CommonPrefixes={Py.Repr(prefixes1)}");
        Ensure(root1.KeyCount == 1, $"bucket 1 KeyCount must be 1; got {Py.Repr(root1.KeyCount)}");

        var root2 = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = b2, Delimiter = "/" });
        var prefixes2 = root2.CommonPrefixes ?? [];
        Ensure(Py.Equal(prefixes2, new[] { Dir1, Dir2 }), $"bucket 2 holds both folders in UTF-8 order; CommonPrefixes={Py.Repr(prefixes2)}");
        Ensure(root2.KeyCount == 2, $"bucket 2 KeyCount must be 2; got {Py.Repr(root2.KeyCount)}");
        Ensure(
            (root1.S3Objects ?? []).Count == 0 && (root2.S3Objects ?? []).Count == 0,
            $"no object lives at either root; got {Py.Repr(Triples(root1.S3Objects ?? []))} and {Py.Repr(Triples(root2.S3Objects ?? []))}");

        // Structural difference: bucket 2 has a folder bucket 1 does not.
        var extra = prefixes2.Except(prefixes1).ToHashSet();
        Ensure(extra.SetEquals([Dir2]), $"bucket 2's extra folder over bucket 1 must be {{{Py.Repr(Dir2)}}}; got {Py.Repr(extra.ToList())}");

        // Size difference under the folder name the two buckets DO share.
        var inner1 = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = b1, Prefix = Dir1, Delimiter = "/" });
        var inner2 = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = b2, Prefix = Dir1, Delimiter = "/" });
        var size1 = inner1.S3Objects[0].Size;
        var size2 = inner2.S3Objects[0].Size;
        Ensure(
            size1 == small.Length && size2 == large.Length,
            $"under the shared folder {Py.Repr(Dir1)}, sizes must be {small.Length} and {large.Length}; got {Py.Repr(size1)} and {Py.Repr(size2)}");
        Ensure(size1 != size2, $"the two buckets' objects under {Py.Repr(Dir1)} must differ in size; both {Py.Repr(size1)}");
    }
}
