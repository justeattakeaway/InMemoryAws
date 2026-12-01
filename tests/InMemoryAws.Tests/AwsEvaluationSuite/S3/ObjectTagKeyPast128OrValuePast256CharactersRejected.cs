// Translated from behavioral/s3/check_object_tag_key_past_128_or_value_past_256_characters_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.object-tag-key-past-128-or-value-past-256-characters-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ObjectTagKeyPast128OrValuePast256CharactersRejected
{
    private static readonly (string, string) KeyTooLong = ("InvalidTag", "The TagKey you have provided is invalid");
    private static readonly (string, string) ValueTooLong = ("InvalidTag", "The TagValue you have provided is invalid");

    /// <summary>
    /// PutObjectTagging accepts a 128-character key with a 256-character value, refuses one more
    /// character in either with InvalidTag, and the object keeps its stored tag set.
    /// </summary>
    [Test]
    [DisplayName("s3.object-tag-key-past-128-or-value-past-256-characters-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-taglen-");
        await S3Fidelity.TagBucket(s3, bucket, "object-tag-key-past-128-or-value-past-256-characters-rejected");
        const string key = "tagged.txt";
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "tag limits" });

        var atLimit = new Dictionary<string, string> { [new string('k', 128)] = new string('v', 256) };
        await PutTags(s3, bucket, key, atLimit);
        var stored = await TagSet(s3, bucket, key);
        Ensure(Same(stored, atLimit), $"after tagging at the limits the object holds keys of lengths {Lengths(stored.Keys)} and values of {Lengths(stored.Values)}");

        var longKey = await Refusal(() => PutTags(s3, bucket, key, new Dictionary<string, string> { [new string('k', 129)] = "v" }));
        Ensure(longKey == KeyTooLong, $"a 129-character tag key answered {S3Fidelity.Repr(longKey)}");
        var afterKey = await TagSet(s3, bucket, key);
        Ensure(Same(afterKey, atLimit), $"the refused key changed the tag set to keys of lengths {Lengths(afterKey.Keys)}");

        var longValue = await Refusal(() => PutTags(s3, bucket, key, new Dictionary<string, string> { ["k"] = new string('v', 257) }));
        Ensure(longValue == ValueTooLong, $"a 257-character tag value answered {S3Fidelity.Repr(longValue)}");
        var afterValue = await TagSet(s3, bucket, key);
        Ensure(Same(afterValue, atLimit), $"the refused value changed the tag set to keys of lengths {Lengths(afterValue.Keys)}");
    }

    private static Task PutTags(IAmazonS3 s3, string bucket, string key, Dictionary<string, string> tags) =>
        s3.PutObjectTaggingAsync(new PutObjectTaggingRequest
        {
            BucketName = bucket,
            Key = key,
            Tagging = new Tagging { TagSet = [.. tags.Select(t => new Tag { Key = t.Key, Value = t.Value })] },
        });

    /// <summary><c>_tag_set(s3, bucket, key)</c>.</summary>
    private static async Task<Dictionary<string, string>> TagSet(IAmazonS3 s3, string bucket, string key) =>
        ((await s3.GetObjectTaggingAsync(new GetObjectTaggingRequest { BucketName = bucket, Key = key })).Tagging ?? [])
            .ToDictionary(t => t.Key, t => t.Value, StringComparer.Ordinal);

    private static bool Same(Dictionary<string, string> a, Dictionary<string, string> b) =>
        a.Count == b.Count && a.All(kv => b.TryGetValue(kv.Key, out var v) && v == kv.Value);

    private static string Lengths(IEnumerable<string> texts) => Py.Repr(texts.Select(t => t.Length).Order().ToList());

    private static async Task<(string? Code, string? Message)> Refusal(Func<Task> call)
    {
        var error = await S3Fidelity.Error(call, "expected a refusal, but the call succeeded");
        return (error.Code, error.Message);
    }
}
