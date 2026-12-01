// Translated from behavioral/s3/check_bucket_tag_set_shares_one_value_across_keys_but_refuses_a_repeated_key.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.bucket-tag-set-shares-one-value-across-keys-but-refuses-a-repeated-key</summary>
[Category("AwsEvaluationSuite")]
public sealed class BucketTagSetSharesOneValueAcrossKeysButRefusesARepeatedKey
{
    private const string Shared = "harbor";
    private static readonly (string Key, string Value)[] First = [("project", Shared), ("cost-center", Shared), ("stage", "blue")];
    private static readonly (string Key, string Value)[] Second = [("project", Shared), ("owner", Shared)];

    /// <summary>
    /// A bucket tag set may give several keys the same value, and that set reads back intact;
    /// only a repeated key is refused, leaving the stored tag set as it was.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/tagging.html
    /// </summary>
    [Test]
    [DisplayName("s3.bucket-tag-set-shares-one-value-across-keys-but-refuses-a-repeated-key")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = FidelityContext.UniqueName("sim2real-tagval-");
        await s3.PutBucketAsync(S3Fidelity.CreateBucketRequest(ctx, bucket));
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, bucket));

        await Put(s3, bucket, First);
        var stored = await AwaitTags(ctx, s3, bucket, Dict(First));
        var holders = stored.Where(kv => (string?)kv.Value == Shared).Select(kv => kv.Key).Order(StringComparer.Ordinal).ToList();
        Ensure(holders.SequenceEqual(["cost-center", "project"]), $"keys holding the shared value are {Py.Repr(holders)}, expected ['cost-center', 'project']");

        var got = await S3Fidelity.ErrorPair(() => Put(s3, bucket, [("project", Shared), ("project", Shared)]), "the call was expected to be refused but returned a response");
        Ensure(got == ("InvalidTag", "Cannot provide multiple Tags with the same key"), $"a tag set repeating the key 'project' answered {S3Fidelity.Repr(got)}");
        var after = await S3Fidelity.BucketTags(s3, bucket);
        Ensure(Py.Equal(after, Dict(First)), $"the refused tag set changed the stored set to {Py.Repr(after)}");

        await Put(s3, bucket, Second);
        var replaced = await AwaitTags(ctx, s3, bucket, Dict(Second));
        Ensure(replaced.Values.All(v => (string?)v == Shared), $"the two-key set sharing one value read back as {Py.Repr(replaced)}");
    }

    private static Dictionary<string, object?> Dict(IEnumerable<(string Key, string Value)> pairs) =>
        pairs.ToDictionary(p => p.Key, p => (object?)p.Value, StringComparer.Ordinal);

    private static Task<PutBucketTaggingResponse> Put(IAmazonS3 s3, string bucket, IEnumerable<(string Key, string Value)> pairs) =>
        s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = bucket, TagSet = [.. pairs.Select(p => new Tag { Key = p.Key, Value = p.Value })] });

    /// <summary><c>_await_tags</c>: reads the tag set (<c>NoSuchTagSet</c> as empty) until it equals <paramref name="want"/>.</summary>
    private static async Task<Dictionary<string, object?>> AwaitTags(FidelityContext ctx, IAmazonS3 s3, string bucket, Dictionary<string, object?> want)
    {
        var left = ctx.TimeLeftSeconds;
        var clock = FidelityTime.StartNew();
        var wait = TimeSpan.FromSeconds(Math.Max(5.0, Math.Min(60.0, left - 10.0)));
        while (true)
        {
            var (tags, error) = await FidelityContext.Capture(() => S3Fidelity.BucketTags(s3, bucket));
            if (error is not null && error.Code != "NoSuchTagSet")
            {
                throw error.Exception;
            }

            var seen = tags ?? [];
            if (Py.Equal(seen, want))
            {
                return seen;
            }

            if (clock.Elapsed >= wait)
            {
                throw Fail($"bucket tag set is {Py.Repr(seen)}, expected {Py.Repr(want)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }
}
