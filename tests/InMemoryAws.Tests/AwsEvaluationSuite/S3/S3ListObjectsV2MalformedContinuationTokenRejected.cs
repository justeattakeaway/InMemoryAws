// Translated from behavioral/s3/check_s3_list_objects_v2_malformed_continuation_token_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3BucketCompare;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-list-objects-v2-malformed-continuation-token-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3ListObjectsV2MalformedContinuationTokenRejected
{
    /// <summary>
    /// A continuation token is a plain sort cursor, not bound to the bucket that minted it: a forged
    /// token is rejected InvalidArgument, but a genuine token still resumes correctly when replayed
    /// against a different bucket, listing whatever sorts after the cursor there.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-list-objects-v2-malformed-continuation-token-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket1 = await Bucket(ctx, "sim2real-scn-tok1-");
        var bucket2 = await Bucket(ctx, "sim2real-scn-tok2-");
        foreach (var key in new[] { Dir1 + Leaf, Dir2 + Leaf })
        {
            await Put(s3, bucket1, key, Body);
        }

        await Put(s3, bucket2, Dir2 + Leaf, Body);

        var first = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket1, MaxKeys = 1 });
        Ensure(
            first.IsTruncated == true && !string.IsNullOrEmpty(first.NextContinuationToken),
            $"MaxKeys=1 over two keys must truncate with a token; got IsTruncated={Py.Repr(first.IsTruncated)}, NextContinuationToken={Py.Repr(first.NextContinuationToken)}");
        var token = first.NextContinuationToken;
        var rest = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket1, MaxKeys = 1, ContinuationToken = token });
        var restKeys = (rest.S3Objects ?? []).Select(o => o.Key).ToList();
        Ensure(Py.Equal(restKeys, new[] { Dir2 + Leaf }), $"the real token must resume at the second key; got {Py.Repr(restKeys)}");

        var (code, message) = await S3Fidelity.ClientError(
            () => s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket1, ContinuationToken = Dir2 }),
            "the call succeeded; real AWS rejects it, so there is no error code");
        Ensure(
            (code, message) == ("InvalidArgument", "The continuation token provided is incorrect"),
            $"a forged continuation token must be rejected InvalidArgument/'The continuation token provided is incorrect'; got {Py.Repr((code, message))}");

        var cross = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket2, ContinuationToken = token });
        var crossKeys = (cross.S3Objects ?? []).Select(o => o.Key).ToList();
        Ensure(
            Py.Equal(crossKeys, new[] { Dir2 + Leaf }),
            $"a continuation token is a plain sort cursor, not bound to the bucket that minted it: bucket1's token (resume after {Py.Repr(Dir1 + Leaf)}) replayed against bucket2 must still list the key there that sorts after it; got {Py.Repr(crossKeys)}");
        Ensure(
            cross.IsTruncated == false,
            $"bucket2 holds nothing past the cursor, so the cross-bucket page must not be truncated; got {Py.Repr(cross.IsTruncated)}");
    }
}
