// Translated from behavioral/s3/check_s3_list_buckets_continuation_skips_a_bucket_deleted_mid_walk.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-list-buckets-continuation-skips-a-bucket-deleted-mid-walk</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3ListBucketsContinuationSkipsABucketDeletedMidWalk
{
    private const string Check = "s3-list-buckets-continuation-skips-a-bucket-deleted-mid-walk";

    /// <summary>
    /// A ListBuckets continuation token issued before a bucket is deleted resumes past it: the next page
    /// holds only the survivors, and the deleted bucket answers GetBucketEncryption with NoSuchBucket.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-list-buckets-continuation-skips-a-bucket-deleted-mid-walk")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var tok = FidelityContext.UniqueName("sim2real-lbdel-");
        var names = new List<string>();
        foreach (var s in new[] { "a", "b", "c", "d" })
        {
            names.Add(await NewNamedBucket(ctx, s3, $"{tok}-{s}"));
        }

        var all = await Names(s3, new ListBucketsRequest { Prefix = tok });
        Ensure(all.SequenceEqual(names), $"all four buckets list under the prefix not met; last result: {Py.Repr(all)}");

        var page1 = await s3.ListBucketsAsync(new ListBucketsRequest { Prefix = tok, MaxBuckets = 2 });
        var names1 = (page1.Buckets ?? []).Select(b => b.BucketName).ToList();
        Ensure(
            names1.SequenceEqual(names[..2]) && !string.IsNullOrEmpty(page1.ContinuationToken),
            $"page 1 must hold the first two buckets and a token; got {Py.Repr(names1)}, token present={Py.Repr(!string.IsNullOrEmpty(page1.ContinuationToken))}");

        var gone = names[2];
        await s3.DeleteBucketAsync(gone);
        var survivors = new[] { names[0], names[1], names[3] };
        var left = await Names(s3, new ListBucketsRequest { Prefix = tok });
        Ensure(left.SequenceEqual(survivors), $"the deleted bucket leaves the prefix listing not met; last result: {Py.Repr(left)}");

        var page2 = await s3.ListBucketsAsync(new ListBucketsRequest { Prefix = tok, MaxBuckets = 2, ContinuationToken = page1.ContinuationToken });
        var names2 = (page2.Buckets ?? []).Select(b => b.BucketName).ToList();
        Ensure(names2.SequenceEqual([names[3]]), $"the continuation must resume past the deleted bucket to the one survivor; got {Py.Repr(names2)}");
        Ensure(page2.ContinuationToken is null, $"the last page must carry no token; got {Py.Repr(page2.ContinuationToken)}");
        // The .NET SDK answers GetBucketEncryption's 404 as an empty success; the refusal is read off the wire.
        var (status, code, message) = await S3Fidelity.Raw(ctx, "GET", $"{gone}?encryption");
        Ensure(status >= 300, "the call succeeded where real AWS rejects it");
        var refused = (code, message);
        Ensure(
            refused == ("NoSuchBucket", "The specified bucket does not exist"),
            $"a bucket deleted mid-walk must answer NoSuchBucket; got {S3Fidelity.Repr(refused)}");
    }

    private static async Task<List<string>> Names(IAmazonS3 s3, ListBucketsRequest request) =>
        [.. ((await s3.ListBucketsAsync(request)).Buckets ?? []).Select(b => b.BucketName)];

    /// <summary><c>_new_named_bucket(ctx, s3, name)</c>: creates the bucket in the check's region, tagged, deleted at cleanup.</summary>
    private static async Task<string> NewNamedBucket(FidelityContext ctx, IAmazonS3 s3, string name)
    {
        await s3.PutBucketAsync(S3Fidelity.CreateBucketRequest(ctx, name));
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, name));
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = name, TagSet = [new Tag { Key = "sim2real-check", Value = Check }] });
        return name;
    }
}
