// Translated from behavioral/s3/check_s3_metrics_cfg_tag_filter_matches_object_tags_written_at_put_and_afterwards.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-metrics-cfg-tag-filter-matches-object-tags-written-at-put-and-afterwards</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3MetricsCfgTagFilterMatchesObjectTagsWrittenAtPutAndAfterwards
{
    /// <summary>
    /// Tags written via the x-amz-tagging header and via PutObjectTagging yield the same tag set.
    /// The metrics tag filter round-trips and matches those tags; an untagged object reports TagSet [].
    /// </summary>
    [Test]
    [DisplayName("s3.s3-metrics-cfg-tag-filter-matches-object-tags-written-at-put-and-afterwards")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        // Request metrics take up to 15 minutes to reach CloudWatch, so only object state is checked.
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-met-");
        await S3Fidelity.PutMetrics(s3, bucket, S3Fidelity.Metrics("ImportantTag", S3Fidelity.MetricsTag(Tag.Key, Tag.Value)));
        var declared = (Dictionary<string, object?>)S3Fidelity.Dig(await S3Fidelity.GetMetrics(s3, bucket, "ImportantTag"), "Filter", "Tag");
        Ensure(
            Py.Equal(declared, S3Fidelity.TagDict(Tag.Key, Tag.Value)),
            "the configuration's tag filter must round-trip verbatim before it can be used as the " +
            $"predicate under test; got {Py.Repr(declared)}");
        // Route 1: tagged in the PutObject request itself, via the x-amz-tagging header.
        await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = "important/at-put.txt",
            InputStream = new MemoryStream("at-put"u8.ToArray()),
            TagSet = [new Tag { Key = Tag.Key, Value = Tag.Value }, new Tag { Key = Second.Key, Value = Second.Value }],
        });
        // Route 2: written, then tagged by a separate call.
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "important/after-put.txt", InputStream = new MemoryStream("after-put"u8.ToArray()) });
        await s3.PutObjectTaggingAsync(new PutObjectTaggingRequest
        {
            BucketName = bucket,
            Key = "important/after-put.txt",
            Tagging = new Tagging { TagSet = [new Tag { Key = Tag.Key, Value = Tag.Value }, new Tag { Key = Second.Key, Value = Second.Value }] },
        });
        // The barrier: an object the filter must not select.
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "important/untagged.txt", InputStream = new MemoryStream("untagged"u8.ToArray()) });
        var keys = (await S3CoreFidelity.ListAllKeys(s3, bucket)).Order(StringComparer.Ordinal).ToList();
        Ensure(
            keys.SequenceEqual(["important/after-put.txt", "important/at-put.txt", "important/untagged.txt"]),
            "all three objects must be readable before their tags can be compared; the bucket lists " +
            $"{Py.Repr(keys)}");
        var atPut = await TagSet(s3, bucket, "important/at-put.txt");
        var afterPut = await TagSet(s3, bucket, "important/after-put.txt");
        var want = new HashSet<(string, string)> { Tag, Second };
        Ensure(
            atPut.SetEquals(want),
            $"the object tagged in its PutObject request must carry exactly {Py.Repr(Sorted(want))}; " +
            $"GetObjectTagging returned {Py.Repr(Sorted(atPut))}");
        Ensure(
            afterPut.SetEquals(atPut),
            "tagging at PUT and tagging afterwards must reach the same object state; the two routes " +
            $"produced {Py.Repr(Sorted(atPut))} and {Py.Repr(Sorted(afterPut))}");
        Ensure(
            atPut.Contains(((string)declared["Key"]!, (string)declared["Value"]!)),
            $"the tag the metrics configuration filters on, {Py.Repr(declared)}, must be one the object actually " +
            $"carries; the object's tags are {Py.Repr(Sorted(atPut))}");
        // The .NET SDK answers an empty TagSet as null, as it does an absent one; botocore tells them
        // apart, so the body is read off the wire.
        var untagged = System.Xml.Linq.XElement.Parse(await S3CoreFidelity.RawBucketSubresource(ctx, $"{bucket}/important/untagged.txt", "tagging"));
        var tagSet = untagged.Elements().FirstOrDefault(e => e.Name.LocalName == "TagSet");
        Ensure(
            tagSet is not null && !tagSet.HasElements,
            "an untagged object must report TagSet as PRESENT AND EMPTY, not absent — the opposite " +
            "convention from the metrics configuration list, which omits its key when there is nothing " +
            $"to report; GetObjectTagging returned {untagged}");
    }

    private static readonly (string Key, string Value) Tag = ("priority", "high");

    private static readonly (string Key, string Value) Second = ("team", "core");

    /// <summary>
    /// An object's tags as a SET of (key, value).
    /// S3 may return header-written tags in a different order from the one they were written in.
    /// </summary>
    private static async Task<HashSet<(string, string)>> TagSet(IAmazonS3 s3, string bucket, string key) =>
        [.. ((await s3.GetObjectTaggingAsync(new GetObjectTaggingRequest { BucketName = bucket, Key = key })).Tagging ?? []).Select(t => (t.Key, t.Value))];

    private static List<(string, string)> Sorted(IEnumerable<(string, string)> tags) => [.. tags.Order()];
}
