// Translated from behavioral/s3/check_put_bucket_tagging_with_an_empty_tag_set_clears_the_bucket_tags.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-bucket-tagging-with-an-empty-tag-set-clears-the-bucket-tags</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutBucketTaggingWithAnEmptyTagSetClearsTheBucketTags
{
    private static readonly (string?, string?) NoTags = ("NoSuchTagSet", "The TagSet does not exist");

    /// <summary>
    /// PutBucketTagging with an empty TagSet is accepted and replaces the bucket's tags with none,
    /// so GetBucketTagging then answers NoSuchTagSet, and a later non-empty TagSet applies again.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_PutBucketTagging.html
    /// </summary>
    [Test]
    [DisplayName("s3.put-bucket-tagging-with-an-empty-tag-set-clears-the-bucket-tags")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = FidelityContext.UniqueName("sim2real-emptytags-");
        await s3.PutBucketAsync(S3Fidelity.CreateBucketRequest(ctx, bucket));
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, bucket));

        var fresh = await Refusal(s3, bucket);
        Ensure(fresh == NoTags, $"a bucket never tagged read {S3Fidelity.Repr(fresh)}, expected {S3Fidelity.Repr(NoTags)}");

        var first = new Dictionary<string, object?>(StringComparer.Ordinal) { ["team"] = "ledger", ["tier"] = "gold" };
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest
        {
            BucketName = bucket,
            TagSet = [.. first.Select(p => new Tag { Key = p.Key, Value = (string?)p.Value })],
        });
        var read = await S3Fidelity.BucketTags(s3, bucket);
        Ensure(Py.Equal(read, first), $"the two-tag set read back {Py.Repr(read)}");

        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = bucket, TagSet = [] });
        var cleared = await Refusal(s3, bucket);
        Ensure(cleared == NoTags, $"after an empty TagSet the bucket's tags read {S3Fidelity.Repr(cleared)}, expected {S3Fidelity.Repr(NoTags)}");

        var again = new Dictionary<string, object?>(StringComparer.Ordinal) { ["team"] = "audit" };
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = bucket, TagSet = [new Tag { Key = "team", Value = "audit" }] });
        read = await S3Fidelity.BucketTags(s3, bucket);
        Ensure(Py.Equal(read, again), $"a TagSet written after the empty one read back {Py.Repr(read)}, expected {Py.Repr(again)}");
    }

    /// <summary><c>_refusal(lambda: s3.get_bucket_tagging(Bucket=bucket))</c>.</summary>
    private static Task<(string? Code, string? Message)> Refusal(IAmazonS3 s3, string bucket) =>
        S3Fidelity.ErrorPair(
            () => s3.GetBucketTaggingAsync(new GetBucketTaggingRequest { BucketName = bucket }),
            "expected S3 to refuse the read, but it answered");
}
