// Translated from behavioral/s3/check_put_bucket_tagging_existing_key_takes_the_new_value.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-bucket-tagging-existing-key-takes-the-new-value</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutBucketTaggingExistingKeyTakesTheNewValue
{
    private const string Check = "put-bucket-tagging-existing-key-takes-the-new-value";

    /// <summary>
    /// Tagging a bucket with a key it already carries replaces that key's value rather than adding a
    /// second entry, and each PutBucketTagging sets the whole tag set, so an omitted key is dropped.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/CostAllocTagging.html
    /// </summary>
    [Test]
    [DisplayName("s3.put-bucket-tagging-existing-key-takes-the-new-value")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = FidelityContext.UniqueName("sim2real-tagset-");
        await s3.PutBucketAsync(S3Fidelity.CreateBucketRequest(ctx, bucket)); // us-east-1 refuses an explicit LocationConstraint
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, bucket));

        var first = Tags(("sim2real", Check), ("stage", "draft"), ("costcentre", "ledger-7"));
        await Put(s3, bucket, first);
        await UntilTags(ctx, s3, bucket, first);

        // The same key with a new value: one entry, the new value, the other keys as they were.
        var second = Tags(("sim2real", Check), ("stage", "published"), ("costcentre", "ledger-7"));
        await Put(s3, bucket, second);
        var seen = await UntilTags(ctx, s3, bucket, second);
        Ensure((string?)seen["stage"] == "published", $"key 'stage' reads {Py.Repr(seen["stage"])}, not 'published'");
        Ensure(seen.Count == 3, $"expected 3 tags after overwriting one value, got {Py.Repr(seen)}");

        // A set that omits a key removes it: the write replaces the set, it does not merge into it.
        var third = Tags(("sim2real", Check), ("stage", "archived"));
        await Put(s3, bucket, third);
        seen = await UntilTags(ctx, s3, bucket, third);
        Ensure(!seen.ContainsKey("costcentre"), $"an omitted key survived the replacing write: {Py.Repr(seen)}");
        Ensure((string?)seen["stage"] == "archived", $"key 'stage' reads {Py.Repr(seen["stage"])}, not 'archived'");
    }

    private static Dictionary<string, object?> Tags(params (string Key, string Value)[] pairs) =>
        pairs.ToDictionary(p => p.Key, p => (object?)p.Value, StringComparer.Ordinal);

    private static Task Put(IAmazonS3 s3, string bucket, Dictionary<string, object?> mapping) =>
        s3.PutBucketTaggingAsync(new PutBucketTaggingRequest
        {
            BucketName = bucket,
            TagSet = [.. mapping.Select(p => new Tag { Key = p.Key, Value = (string?)p.Value })],
        });

    /// <summary><c>_tag_map(s3, bucket)</c>: the bucket's tags as a key to value map; a repeated key fails the check.</summary>
    private static async Task<Dictionary<string, object?>> TagMap(IAmazonS3 s3, string bucket)
    {
        var pairs = (await s3.GetBucketTaggingAsync(new GetBucketTaggingRequest { BucketName = bucket })).TagSet ?? [];
        var keys = pairs.Select(p => p.Key).ToList();
        Ensure(keys.Count == keys.Distinct(StringComparer.Ordinal).Count(), $"GetBucketTagging listed a key twice: {Py.Repr(keys.Order(StringComparer.Ordinal).ToList())}");
        return pairs.ToDictionary(p => p.Key, p => (object?)p.Value, StringComparer.Ordinal);
    }

    /// <summary><c>_until_tags(ctx, s3, bucket, want)</c>: reads the bucket's tags until they equal <paramref name="want"/>.</summary>
    private static async Task<Dictionary<string, object?>> UntilTags(FidelityContext ctx, IAmazonS3 s3, string bucket, Dictionary<string, object?> want)
    {
        var deadline = Math.Max(15.0, Math.Min(90.0, ctx.TimeLeftSeconds - 30.0));
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var seen = await TagMap(s3, bucket);
            if (Py.Equal(seen, want))
            {
                return seen;
            }

            if (clock.Elapsed.TotalSeconds > deadline)
            {
                throw Fail($"bucket tags settled at {Py.Repr(seen)}, expected {Py.Repr(want)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }
}
