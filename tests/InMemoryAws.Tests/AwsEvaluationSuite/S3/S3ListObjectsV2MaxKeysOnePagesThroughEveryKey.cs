// Translated from behavioral/s3/check_s3_list_objects_v2_max_keys_one_pages_through_every_key.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3BucketCompare;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-list-objects-v2-max-keys-one-pages-through-every-key</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3ListObjectsV2MaxKeysOnePagesThroughEveryKey
{
    /// <summary>
    /// Prefix-scoped MaxKeys=1 pagination walks one folder's keys at a time and never admits the
    /// other folder's key, which a per-folder size comparison depends on to total each folder alone.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-list-objects-v2-max-keys-one-pages-through-every-key")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await Bucket(ctx, "sim2real-scn-page-");
        var keys = new[] { Dir1 + Leaf, Dir1 + "b.txt", Dir2 + Leaf }.Order(StringComparer.Ordinal).ToList();
        foreach (var key in keys)
        {
            await Put(s3, bucket, key, Body);
        }

        var dir1Keys = keys.Where(k => k.StartsWith(Dir1, StringComparison.Ordinal)).ToList();
        var dir2Keys = keys.Where(k => k.StartsWith(Dir2, StringComparison.Ordinal)).ToList();

        var dir1Pages = await WalkPrefix(s3, bucket, Dir1);
        var walked1 = dir1Pages.Select(p => (p.S3Objects ?? []).Select(o => o.Key).ToList()).ToList();
        var want1 = dir1Keys.Select(k => new[] { k }).ToList();
        Ensure(Py.Equal(walked1, want1), $"Prefix={Py.Repr(Dir1)} MaxKeys=1 must walk {Py.Repr(want1)} one key per page; got {Py.Repr(walked1)}");
        var truncated1 = dir1Pages.Select(p => p.IsTruncated).ToList();
        Ensure(Py.Equal(truncated1, new[] { true, false }), $"{Py.Repr(Dir1)} holds two keys, so its pages must read IsTruncated True, False; got {Py.Repr(truncated1)}");
        Ensure(
            dir1Pages[^1].NextContinuationToken is null,
            $"the last page under {Py.Repr(Dir1)} must carry no token; got {Py.Repr(dir1Pages[^1].NextContinuationToken)}");
        var leakedIntoDir1 = walked1.SelectMany(k => k).Intersect(dir2Keys).ToList();
        Ensure(leakedIntoDir1.Count == 0, $"Prefix={Py.Repr(Dir1)} pagination admitted a key outside the prefix: {Py.Repr(leakedIntoDir1)}");

        var dir2Pages = await WalkPrefix(s3, bucket, Dir2);
        var walked2 = dir2Pages.Select(p => (p.S3Objects ?? []).Select(o => o.Key).ToList()).ToList();
        var want2 = dir2Keys.Select(k => new[] { k }).ToList();
        Ensure(Py.Equal(walked2, want2), $"Prefix={Py.Repr(Dir2)} MaxKeys=1 must walk {Py.Repr(want2)}; got {Py.Repr(walked2)}");
        var truncated2 = dir2Pages.Select(p => p.IsTruncated).ToList();
        Ensure(Py.Equal(truncated2, new[] { false }), $"{Py.Repr(Dir2)} holds one key, so its single page must read IsTruncated False; got {Py.Repr(truncated2)}");
        Ensure(
            dir2Pages[^1].NextContinuationToken is null,
            $"the only page under {Py.Repr(Dir2)} must carry no token; got {Py.Repr(dir2Pages[^1].NextContinuationToken)}");
        var leakedIntoDir2 = walked2.SelectMany(k => k).Intersect(dir1Keys).ToList();
        Ensure(leakedIntoDir2.Count == 0, $"Prefix={Py.Repr(Dir2)} pagination admitted a key outside the prefix: {Py.Repr(leakedIntoDir2)}");

        Ensure(
            (await ListAll(s3, bucket)).Select(o => o.Key).SequenceEqual(keys),
            "the unfiltered, unpaged listing must still agree on the full set");
    }

    /// <summary><c>_walk_prefix(s3, bucket, prefix)</c>: every ListObjectsV2 page under the prefix, walked one key at a time.</summary>
    private static async Task<List<ListObjectsV2Response>> WalkPrefix(IAmazonS3 s3, string bucket, string prefix)
    {
        var pages = new List<ListObjectsV2Response>();
        string? token = null;
        while (true)
        {
            var resp = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, Prefix = prefix, MaxKeys = 1, ContinuationToken = token });
            pages.Add(resp);
            Ensure(pages.Count <= 10, $"MaxKeys=1 under {Py.Repr(prefix)} must not need {pages.Count} pages");
            token = resp.NextContinuationToken;
            if (resp.IsTruncated != true)
            {
                break;
            }

            Ensure(!string.IsNullOrEmpty(token), "a truncated page must carry NextContinuationToken");
        }

        return pages;
    }
}
