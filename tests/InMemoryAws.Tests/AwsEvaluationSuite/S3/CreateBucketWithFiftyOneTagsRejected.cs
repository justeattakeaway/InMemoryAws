// Translated from behavioral/s3/check_create_bucket_with_fifty_one_tags_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.create-bucket-with-fifty-one-tags-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateBucketWithFiftyOneTagsRejected
{
    private const string Check = "create-bucket-with-fifty-one-tags-rejected";
    private const int TagLimit = 50;
    private static readonly (string? Code, string? Message) OverLimit = ("BadRequest", "Bucket tag count cannot be greater than 50");

    /// <summary>
    /// CreateBucket refuses 51 tags in CreateBucketConfiguration with BadRequest and creates nothing,
    /// and the same name then accepts exactly 50 tags, which GetBucketTagging returns as sent.
    /// </summary>
    [Test]
    [DisplayName("s3.create-bucket-with-fifty-one-tags-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = FidelityContext.UniqueName("sim2real-tagcap-");
        // Registered first: if the over-limit create is wrongly accepted, the bucket still goes.
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, bucket));

        var over = await S3Fidelity.ErrorPair(() => Create(ctx, s3, bucket, TagLimit + 1), "the call was expected to be refused but returned a response");
        Ensure(over == OverLimit, $"51 tags at create: expected {S3Fidelity.Repr(OverLimit)}, got {S3Fidelity.Repr(over)}");

        var absent = await S3Fidelity.HeadErrorPair(() => s3.HeadBucketAsync(new HeadBucketRequest { BucketName = bucket }), "the call was expected to be refused but returned a response");
        Ensure(absent == ("404", "Not Found"), $"refused create must leave no bucket: HeadBucket gave {S3Fidelity.Repr(absent)}");

        await Create(ctx, s3, bucket, TagLimit);
        var stored = (await s3.GetBucketTaggingAsync(new GetBucketTaggingRequest { BucketName = bucket })).TagSet ?? [];
        var want = TagSet(TagLimit).ToDictionary(t => t.Key, t => t.Value, StringComparer.Ordinal);
        var got = stored.ToDictionary(t => t.Key, t => t.Value, StringComparer.Ordinal);
        Ensure(stored.Count == TagLimit, $"bucket created with 50 tags holds {stored.Count}");
        var missing = want.Keys.Except(got.Keys).Order(StringComparer.Ordinal).ToList();
        Ensure(want.Count == got.Count && want.All(kv => got.TryGetValue(kv.Key, out var v) && v == kv.Value),
            $"stored tags differ from those sent: missing {Py.Repr(missing)}");

        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "probe.txt", InputStream = new MemoryStream("tagged bucket is usable"u8.ToArray()) });
        var body = await S3Fidelity.GetBytes(s3, bucket, "probe.txt");
        Ensure(body.AsSpan().SequenceEqual("tagged bucket is usable"u8), $"object in the created bucket read back as {Py.Repr(body)}");
    }

    /// <summary><c>_tag_set(count)</c>: <paramref name="count"/> distinct tags, the first being the cleanup tag.</summary>
    private static List<Tag> TagSet(int count) =>
        [new Tag { Key = "sim2real", Value = Check }, .. Enumerable.Range(1, count - 1).Select(i => new Tag { Key = $"cost-centre-{i:00}", Value = $"cc{i * 7:000}" })];

    private static Task<PutBucketResponse> Create(FidelityContext ctx, IAmazonS3 s3, string bucket, int tagCount)
    {
        var request = S3Fidelity.CreateBucketRequest(ctx, bucket, alwaysLocate: true);
        request.PutBucketConfiguration.Tags = TagSet(tagCount);
        return s3.PutBucketAsync(request);
    }
}
