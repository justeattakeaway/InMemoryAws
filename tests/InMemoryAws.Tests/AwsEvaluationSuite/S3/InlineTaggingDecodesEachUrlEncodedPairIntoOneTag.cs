// Translated from behavioral/s3/check_inline_tagging_decodes_each_url_encoded_pair_into_one_tag.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.inline-tagging-decodes-each-url-encoded-pair-into-one-tag</summary>
[Category("AwsEvaluationSuite")]
public sealed class InlineTaggingDecodesEachUrlEncodedPairIntoOneTag
{
    private const string Check = "inline-tagging-decodes-each-url-encoded-pair-into-one-tag";

    /// <summary>Every character S3 allows in a tag besides letters and digits, plus two keys that differ by case.</summary>
    private static readonly (string Key, string Value)[] Pairs =
    [
        ("cost center", "a+b"),
        ("route", "/north/east:7"),
        ("formula", "k=v"),
        ("contact", "ops@example.com"),
        ("Tier", "gold_1.5"),
        ("tier", "silver-2"),
    ];

    /// <summary>
    /// A percent-encoded x-amz-tagging header becomes one tag per pair, keys and values decoded,
    /// and holds exactly the tag set the XML tagging body stores for the same pairs.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/object-tagging.html
    /// </summary>
    [Test]
    [DisplayName("s3.inline-tagging-decodes-each-url-encoded-pair-into-one-tag")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-tagenc-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        var want = SortedPairs(Pairs);

        // urlencode(_PAIRS, quote_via=quote, safe=""), sent as the x-amz-tagging header exactly as written.
        var header = string.Join("&", Pairs.Select(p => Uri.EscapeDataString(p.Key) + "=" + Uri.EscapeDataString(p.Value)));
        var tagging = ctx.S3ClientBeforeSign(request =>
        {
            if (request.OriginalRequest is PutObjectRequest)
            {
                S3Fidelity.SetRequestHeader(request, "x-amz-tagging", header);
            }
        });
        await tagging.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "inline.txt", InputStream = new MemoryStream("tagged at upload"u8.ToArray()) });
        var inline = await TagSet(s3, bucket, "inline.txt");
        Ensure(
            inline.Count == Pairs.Length,
            $"the header carried {Pairs.Length} pairs but GetObjectTagging returned {inline.Count} entries: {Py.Repr(inline.Select(t => new Dictionary<string, string> { ["Key"] = t.Key, ["Value"] = t.Value }).ToList())}");
        var inlinePairs = SortedPairs(inline.Select(t => (t.Key, t.Value)));
        Ensure(inlinePairs.SequenceEqual(want), $"decoded tag set {Py.Repr(inlinePairs)}, expected {Py.Repr(want)}");

        using (var body = await s3.GetObjectAsync(bucket, "inline.txt"))
        {
            Ensure(body.TagCount == Pairs.Length, $"GetObject reported TagCount {Py.Repr(body.TagCount)}, expected {Pairs.Length}");
            Ensure((await S3Fidelity.ReadBody(body)).AsSpan().SequenceEqual("tagged at upload"u8), "the object body changed on a tagged upload");
        }

        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "subresource.txt", InputStream = new MemoryStream("tagged afterwards"u8.ToArray()) });
        await s3.PutObjectTaggingAsync(new PutObjectTaggingRequest
        {
            BucketName = bucket,
            Key = "subresource.txt",
            Tagging = new Tagging { TagSet = [.. Pairs.Select(p => new Tag { Key = p.Key, Value = p.Value })] },
        });
        var later = SortedPairs((await TagSet(s3, bucket, "subresource.txt")).Select(t => (t.Key, t.Value)));
        Ensure(later.SequenceEqual(inlinePairs), $"the XML tag set {Py.Repr(later)} differs from the header's {Py.Repr(inlinePairs)}");
    }

    private static async Task<List<Tag>> TagSet(IAmazonS3 s3, string bucket, string key) =>
        (await s3.GetObjectTaggingAsync(new GetObjectTaggingRequest { BucketName = bucket, Key = key })).Tagging ?? [];

    /// <summary><c>sorted(_pairs(tag_set))</c>: the distinct (key, value) pairs, sorted.</summary>
    private static List<(string Key, string Value)> SortedPairs(IEnumerable<(string Key, string Value)> pairs) =>
        [.. pairs.Distinct().OrderBy(p => p.Key, StringComparer.Ordinal).ThenBy(p => p.Value, StringComparer.Ordinal)];
}
