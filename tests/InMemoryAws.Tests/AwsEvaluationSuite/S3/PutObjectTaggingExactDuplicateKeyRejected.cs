// Translated from behavioral/s3/check_put_object_tagging_exact_duplicate_key_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-object-tagging-exact-duplicate-key-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutObjectTaggingExactDuplicateKeyRejected
{
    private const string Check = "put-object-tagging-exact-duplicate-key-rejected";
    private const string Message = "Cannot provide multiple Tags with the same key";
    private static readonly (string Key, string Value)[] Original = [("Team", "core")];
    private static readonly (string Key, string Value)[] Duplicate = [("Region", "north"), ("Region", "south")];
    private static readonly (string Key, string Value)[] CaseVariant = [("Region", "north"), ("region", "south")];

    /// <summary>
    /// A tag set naming one key twice is refused InvalidTag and leaves the old tags in place, while
    /// the same set with the second key differing only in case is accepted as two tags.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/object-tagging.html
    /// </summary>
    [Test]
    [DisplayName("s3.put-object-tagging-exact-duplicate-key-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-tagdup-");
        const string key = "reports/summary.csv";
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "a,b\n1,2\n" });

        await PutTags(s3, bucket, key, Original);
        var original = Sorted(Original);
        Ensure((await TagSet(s3, bucket, key)).SequenceEqual(original), "the control tag set did not land");

        var got = await S3Fidelity.ErrorPair(() => PutTags(s3, bucket, key, Duplicate), "the call was expected to be refused but succeeded");
        Ensure(
            got == ("InvalidTag", Message),
            $"a tag set naming 'Region' twice gave {S3Fidelity.Repr(got)}, expected ('InvalidTag', {Py.Repr(Message)})");
        var after = await TagSet(s3, bucket, key);
        Ensure(after.SequenceEqual(original), $"the refused write changed the tags from {Py.Repr(original)} to {Py.Repr(after)}");

        await PutTags(s3, bucket, key, CaseVariant);
        var variant = Sorted(CaseVariant);
        var landed = await TagSet(s3, bucket, key);
        Ensure(landed.SequenceEqual(variant), $"the case-variant tag set read back {Py.Repr(landed)}, expected {Py.Repr(variant)}");
    }

    private static Task<PutObjectTaggingResponse> PutTags(IAmazonS3 s3, string bucket, string key, (string Key, string Value)[] tags) =>
        s3.PutObjectTaggingAsync(new PutObjectTaggingRequest
        {
            BucketName = bucket,
            Key = key,
            Tagging = new Tagging { TagSet = [.. tags.Select(t => new Tag { Key = t.Key, Value = t.Value })] },
        });

    /// <summary><c>_tag_set(s3, bucket, key)</c>: the object's tags as sorted (key, value) pairs.</summary>
    private static async Task<List<(string, string)>> TagSet(IAmazonS3 s3, string bucket, string key) =>
        Sorted((await S3Fidelity.ReadObjectTagSet(s3, bucket, key)).Select(t => (t.Key, t.Value)));

    private static List<(string, string)> Sorted(IEnumerable<(string Key, string Value)> pairs) =>
        [.. pairs.OrderBy(p => p.Key, StringComparer.Ordinal).ThenBy(p => p.Value, StringComparer.Ordinal).Select(p => (p.Key, p.Value))];
}
