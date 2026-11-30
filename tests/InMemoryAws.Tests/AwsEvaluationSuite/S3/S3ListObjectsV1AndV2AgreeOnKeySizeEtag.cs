// Translated from behavioral/s3/check_s3_list_objects_v1_and_v2_agree_on_key_size_etag.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3BucketCompare;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-list-objects-v1-and-v2-agree-on-key-size-etag</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3ListObjectsV1AndV2AgreeOnKeySizeEtag
{
    /// <summary>
    /// ListObjects (v1) and ListObjectsV2 report the same (Key, Size, ETag) triples in key order.
    /// Only v1 carries Owner by default and v2 reports KeyCount, so both views come from one store.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-list-objects-v1-and-v2-agree-on-key-size-etag")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await Bucket(ctx, "sim2real-scn-v1v2-");
        var seeded = new Dictionary<string, byte[]>
        {
            [Dir2 + Leaf] = Body,
            [Dir1 + Leaf] = Body,
            [Dir1 + "notes.txt"] = "a longer second document"u8.ToArray(),
        };
        foreach (var (key, body) in seeded)
        {
            await Put(s3, bucket, key, body);
        }

        var v2 = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket });
        var v1 = await s3.ListObjectsAsync(new ListObjectsRequest { BucketName = bucket });
        var t2 = Triples(v2.S3Objects ?? []);
        var t1 = Triples(v1.S3Objects ?? []);
        var want = seeded.Keys.Order(StringComparer.Ordinal).Select(k => (k, (long)seeded[k].Length, S3Fidelity.Md5ETag(seeded[k]))).ToList();
        Ensure(Py.Equal(t2, want), $"ListObjectsV2 must list {Py.Repr(want)} in key order; got {Py.Repr(t2)}");
        Ensure(Py.Equal(t1, t2), $"ListObjects (v1) must agree with v2: v1 {Py.Repr(t1)}, v2 {Py.Repr(t2)}");
        Ensure(v2.KeyCount == 3, $"v2 KeyCount must be 3; got {Py.Repr(v2.KeyCount)}");
        Ensure((v1.S3Objects ?? []).All(o => o.Owner is not null), $"v1 always returns Owner; entries {Py.Repr((v1.S3Objects ?? []).Select(o => o.Key).ToList())}");
        Ensure(!(v2.S3Objects ?? []).Any(o => o.Owner is not null), $"v2 omits Owner unless FetchOwner=true; entries {Py.Repr((v2.S3Objects ?? []).Select(o => o.Key).ToList())}");
    }
}
