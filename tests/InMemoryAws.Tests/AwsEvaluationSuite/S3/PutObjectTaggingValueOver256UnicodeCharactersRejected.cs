// Translated from behavioral/s3/check_put_object_tagging_value_over_256_unicode_characters_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-object-tagging-value-over-256-unicode-characters-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutObjectTaggingValueOver256UnicodeCharactersRejected
{
    // A two-byte UTF-8 character: the limit counts characters, so 256 of them is 512 bytes and legal.
    private const char Letter = 'é';
    private const int Limit = 256;

    /// <summary>
    /// PutObjectTagging accepts a tag value of exactly 256 Unicode characters, refuses 257 with
    /// InvalidTag, and the refused write leaves the object's stored tag set unchanged.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/object-tagging.html
    /// </summary>
    [Test]
    [DisplayName("s3.put-object-tagging-value-over-256-unicode-characters-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-tagval-");

        const string key = "catalog/entry.txt";
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "entry" });

        var atLimit = new string(Letter, Limit);
        await PutTags(s3, bucket, key, ("note", atLimit));
        var stored = await S3Fidelity.ReadObjectTagSet(s3, bucket, key);
        Ensure(IsOnly(stored, "note", atLimit), $"a {Limit}-character value read back as {Lengths(stored)}");

        var over = new string(Letter, Limit + 1);
        var got = await S3Fidelity.ErrorPair(() => PutTags(s3, bucket, key, ("note", over), ("extra", "x")), "the call was expected to be refused but succeeded");
        Ensure(got == ("InvalidTag", "The TagValue you have provided is invalid"), $"a {Limit + 1}-character tag value was answered {S3Fidelity.Repr(got)}");

        var after = await S3Fidelity.ReadObjectTagSet(s3, bucket, key);
        Ensure(IsOnly(after, "note", atLimit), $"the refused write changed the tag set to {Lengths(after)}");
    }

    private static Task<PutObjectTaggingResponse> PutTags(IAmazonS3 s3, string bucket, string key, params (string Key, string Value)[] tags) =>
        s3.PutObjectTaggingAsync(new PutObjectTaggingRequest
        {
            BucketName = bucket,
            Key = key,
            Tagging = new Tagging { TagSet = [.. tags.Select(t => new Tag { Key = t.Key, Value = t.Value })] },
        });

    /// <summary><c>tag_set == [{"Key": key, "Value": value}]</c>.</summary>
    private static bool IsOnly(List<Tag> tags, string key, string value) => tags is [var only] && only.Key == key && only.Value == value;

    /// <summary><c>[(t['Key'], len(t['Value'])) for t in tag_set]</c>.</summary>
    private static string Lengths(List<Tag> tags) => Py.Repr(tags.Select(t => (t.Key, t.Value?.Length ?? 0)).ToList());
}
