// Translated from behavioral/s3/check_s3_object_tag_set_returns_to_its_upload_tags_once_the_added_keys_are_removed.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-object-tag-set-returns-to-its-upload-tags-once-the-added-keys-are-removed</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3ObjectTagSetReturnsToItsUploadTagsOnceTheAddedKeysAreRemoved
{
    private const string Check = "s3-object-tag-set-returns-to-its-upload-tags-once-the-added-keys-are-removed";

    /// <summary>
    /// Removing the tag keys just added restores the tag set an object was uploaded with, as
    /// GetObjectTagging and GetObject's tag count both read it, and never rewrites the object.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-object-tag-set-returns-to-its-upload-tags-once-the-added-keys-are-removed")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-otag-");

        const string key = "ledger/entry-0001.csv";
        var body = "id,amount\n1,42\n"u8.ToArray();
        await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = key,
            InputStream = new MemoryStream(body),
            TagSet = [new Tag { Key = "team", Value = "ledger" }, new Tag { Key = "tier", Value = "cold" }],
        });
        var etag = (await S3Fidelity.HeadObject(s3, bucket, key)).ETag;

        var before = await TagMap(s3, bucket, key);
        Ensure(Py.Equal(before, new Dictionary<string, string> { ["team"] = "ledger", ["tier"] = "cold" }), $"upload tags read back as {Py.Repr(before)}");
        Ensure(await TagCount(ctx, bucket, key) == 2, "GetObject should count the two upload tags");

        var added = new Dictionary<string, string> { ["review"] = "pending", ["owner"] = "ops" };
        var merged = new Dictionary<string, string>(before);
        foreach (var (k, v) in added)
        {
            merged[k] = v;
        }

        await PutTags(s3, bucket, key, [.. merged.Select(t => new Tag { Key = t.Key, Value = t.Value })]);
        Ensure(Py.Equal(await TagMap(s3, bucket, key), merged), "the widened tag set did not read back");
        Ensure(await TagCount(ctx, bucket, key) == 4, "GetObject should count four tags after widening");

        var current = (await s3.GetObjectTaggingAsync(new GetObjectTaggingRequest { BucketName = bucket, Key = key })).Tagging;
        var narrowed = (current ?? []).Where(t => !added.ContainsKey(t.Key)).ToList();
        await PutTags(s3, bucket, key, narrowed);

        var restored = await TagMap(s3, bucket, key);
        Ensure(
            Py.Equal(restored, before),
            $"removing {Py.Repr(added.Keys.Order(StringComparer.Ordinal).ToList())} should restore {Py.Repr(before)}, got {Py.Repr(restored)}");
        Ensure(await TagCount(ctx, bucket, key) == 2, "GetObject should count the two restored tags");
        var head = await S3Fidelity.HeadObject(s3, bucket, key);
        Ensure(head.ETag == etag, $"retagging changed the object's ETag from {Py.Repr(etag)} to {Py.Repr(head.ETag)}");
        var data = await S3Fidelity.GetBytes(s3, bucket, key);
        Ensure(data.AsSpan().SequenceEqual(body), $"retagging changed the object's bytes: {Py.Repr(data)}");

        // An object uploaded with no tags returns to an empty tag set after DeleteObjectTagging.
        const string bare = "ledger/entry-0002.csv";
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = bare, InputStream = new MemoryStream(body) });
        Ensure((await TagMap(s3, bucket, bare)).Count == 0, "an object uploaded without tags reads back tagged");
        await PutTags(s3, bucket, bare, [new Tag { Key = "review", Value = "pending" }]);
        Ensure(await TagCount(ctx, bucket, bare) == 1, "GetObject should count the one added tag");
        await s3.DeleteObjectTaggingAsync(new DeleteObjectTaggingRequest { BucketName = bucket, Key = bare });
        Ensure((await TagMap(s3, bucket, bare)).Count == 0, "DeleteObjectTagging should return the tag set to empty");
        Ensure(await TagCount(ctx, bucket, bare) is null, "GetObject still reports a tag count with no tags left");
        Ensure(Py.Equal(await TagMap(s3, bucket, key), before), "untagging one object changed another object's tags");
    }

    private static Task PutTags(IAmazonS3 s3, string bucket, string key, List<Tag> tags) =>
        s3.PutObjectTaggingAsync(new PutObjectTaggingRequest { BucketName = bucket, Key = key, Tagging = new Tagging { TagSet = tags } });

    private static async Task<Dictionary<string, string>> TagMap(IAmazonS3 s3, string bucket, string key) =>
        ((await s3.GetObjectTaggingAsync(new GetObjectTaggingRequest { BucketName = bucket, Key = key })).Tagging ?? []).ToDictionary(t => t.Key, t => t.Value);

    /// <summary>
    /// <c>_tag_count(s3, bucket, key)</c>: the <c>x-amz-tagging-count</c> GetObject reports, or null when
    /// the header is absent. The .NET SDK reads an absent count as 0, so the header is read off the wire.
    /// </summary>
    private static async Task<int?> TagCount(FidelityContext ctx, string bucket, string key)
    {
        var raw = await S3Fidelity.RawObject(ctx, HttpMethod.Get, bucket, key);
        return raw.Header("x-amz-tagging-count") is { } text ? int.Parse(text, CultureInfo.InvariantCulture) : null;
    }
}
