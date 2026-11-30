// Translated from behavioral/s3/check_object_tag_keys_differing_only_in_case_are_distinct_tags.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.object-tag-keys-differing-only-in-case-are-distinct-tags</summary>
[Category("AwsEvaluationSuite")]
public sealed class ObjectTagKeysDifferingOnlyInCaseAreDistinctTags
{
    /// <summary>Three keys that fold to one string case-insensitively, and values that differ only in case.</summary>
    private static readonly (string Key, string Value)[] AtWrite = [("Stage", "Blue"), ("stage", "blue"), ("STAGE", "BLUE")];

    private static readonly (string Key, string Value)[] Replaced = [("Owner", "Ops"), ("owner", "ops")];

    /// <summary>
    /// Object tag keys and values are case sensitive: keys differing only in case are separate tags,
    /// on the x-amz-tagging header, on PutObjectTagging and through a tag-preserving CopyObject.
    /// </summary>
    [Test]
    [DisplayName("s3.object-tag-keys-differing-only-in-case-are-distinct-tags")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-tagcase-");
        await S3Fidelity.TagBucket(s3, bucket, "object-tag-keys-differing-only-in-case-are-distinct-tags");
        const string key = "tagged/source.txt";
        var body = "case-sensitive tag keys"u8.ToArray();

        // urllib.parse.urlencode(_AT_WRITE), sent as the x-amz-tagging header.
        await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = key,
            InputStream = new MemoryStream(body),
            TagSet = [.. AtWrite.Select(t => new Tag { Key = t.Key, Value = t.Value })],
        });

        var atWrite = await Pairs(s3, bucket, key);
        var wantAtWrite = Sorted(AtWrite);
        Ensure(atWrite.SequenceEqual(wantAtWrite), $"tags written with the object came back as {Py.Repr(atWrite)}, expected {Py.Repr(wantAtWrite)}");
        using (var got = await s3.GetObjectAsync(bucket, key))
        {
            Ensure((await S3Fidelity.ReadBody(got)).SequenceEqual(body), "the tagged object's bytes did not read back unchanged");
            Ensure(got.TagCount == AtWrite.Length, $"GetObject TagCount was {Py.Repr(got.TagCount)}, expected {AtWrite.Length} distinct tags");
        }

        await s3.PutObjectTaggingAsync(new PutObjectTaggingRequest
        {
            BucketName = bucket,
            Key = key,
            Tagging = new Tagging { TagSet = [.. Replaced.Select(t => new Tag { Key = t.Key, Value = t.Value })] },
        });
        var replaced = await Pairs(s3, bucket, key);
        Ensure(replaced.SequenceEqual(Sorted(Replaced)), $"PutObjectTagging left {Py.Repr(replaced)}, expected exactly {Py.Repr(Sorted(Replaced))}");
        using (var got = await s3.GetObjectAsync(bucket, key))
        {
            Ensure(got.TagCount == Replaced.Length, "GetObject TagCount does not count the two case-variant keys separately");
        }

        const string copyKey = "tagged/copy.txt";
        await s3.CopyObjectAsync(new CopyObjectRequest { SourceBucket = bucket, SourceKey = key, DestinationBucket = bucket, DestinationKey = copyKey });
        var copied = await Pairs(s3, bucket, copyKey);
        Ensure(copied.SequenceEqual(Sorted(Replaced)), $"CopyObject with the default COPY directive carried {Py.Repr(copied)}, expected {Py.Repr(Sorted(Replaced))}");
        var copyBody = await S3Fidelity.GetBytes(s3, bucket, copyKey);
        Ensure(copyBody.SequenceEqual(body), $"the copy read back {Py.Repr(copyBody)}, expected {Py.Repr(body)}");
    }

    /// <summary><c>_pairs(s3, bucket, key)</c>: the object's tag set as sorted (key, value) pairs.</summary>
    private static async Task<List<(string Key, string Value)>> Pairs(IAmazonS3 s3, string bucket, string key) =>
        Sorted(((await s3.GetObjectTaggingAsync(new GetObjectTaggingRequest { BucketName = bucket, Key = key })).Tagging ?? []).Select(t => (t.Key, t.Value)));

    private static List<(string Key, string Value)> Sorted(IEnumerable<(string Key, string Value)> pairs) =>
        [.. pairs.OrderBy(p => p.Key, StringComparer.Ordinal).ThenBy(p => p.Value, StringComparer.Ordinal)];
}
