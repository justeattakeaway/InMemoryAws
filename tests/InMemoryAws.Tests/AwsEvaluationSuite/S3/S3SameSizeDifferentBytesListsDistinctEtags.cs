// Translated from behavioral/s3/check_s3_same_size_different_bytes_lists_distinct_etags.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3BucketCompare;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-same-size-different-bytes-lists-distinct-etags</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3SameSizeDifferentBytesListsDistinctEtags
{
    /// <summary>
    /// Two equal-length objects whose bytes differ list equal Sizes but distinct, content-derived ETags.
    /// Each ETag must be the MD5 of its OWN body, not a function of length, key or bucket.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-same-size-different-bytes-lists-distinct-etags")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        (string, string)[] tags = [("sim2real", "audit")];
        var b1 = await Bucket(ctx, "sim2real-scn-diff1-", tags: tags);
        var b2 = await Bucket(ctx, "sim2real-scn-diff2-", tags: tags);
        byte[] other = [.. Body[..^1], (byte)'?'];
        Ensure(other.Length == Body.Length, "the variant body must keep the same length");
        await Put(s3, b1, Dir1 + Leaf, Body);
        await Put(s3, b2, Dir2 + Leaf, other);

        var l1 = await ListAll(s3, b1);
        var l2 = await ListAll(s3, b2);
        Ensure(l1.Count == 1 && l2.Count == 1, $"each bucket holds one object; listings returned {Py.Repr(Triples(l1))} and {Py.Repr(Triples(l2))}");
        Ensure(l1[0].Size == l2[0].Size && l2[0].Size == 14, $"both bodies are 14 bytes; listings report {Py.Repr(l1[0].Size)} and {Py.Repr(l2[0].Size)}");
        Ensure(l1[0].ETag != l2[0].ETag, $"different bytes of equal length must list DIFFERENT ETags; both read {Py.Repr(l1[0].ETag)}");
        var want = (S3Fidelity.Md5ETag(Body), S3Fidelity.Md5ETag(other));
        Ensure(
            (l1[0].ETag, l2[0].ETag) == want,
            $"each ETag must be its own body's MD5: expected {Py.Repr(want)}, got {Py.Repr((l1[0].ETag, l2[0].ETag))}");
    }
}
