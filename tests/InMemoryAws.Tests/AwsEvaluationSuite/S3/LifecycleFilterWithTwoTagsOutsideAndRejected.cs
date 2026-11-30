// Translated from behavioral/s3/check_lifecycle_filter_with_two_tags_outside_and_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.lifecycle-filter-with-two-tags-outside-and-rejected</summary>
/// <remarks>
/// The check rewrites the serialized document in a botocore hook so a second Tag sits beside the
/// first; the port sends the document botocore serializes, so rewritten, through
/// <see cref="S3Fidelity.PutLifecycleDocument"/>.
/// </remarks>
[Category("AwsEvaluationSuite")]
public sealed class LifecycleFilterWithTwoTagsOutsideAndRejected
{
    private const string Check = "lifecycle-filter-with-two-tags-outside-and-rejected";

    /// <summary>
    /// A lifecycle Filter holding two Tag elements side by side is refused MalformedXML and leaves
    /// the stored configuration as it was; the same two tags wrapped in And are accepted.
    /// </summary>
    [Test]
    [DisplayName("s3.lifecycle-filter-with-two-tags-outside-and-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-lcand-");
        var budget = Math.Max(10.0, Math.Min(60.0, ctx.TimeLeftSeconds / 4));

        var wrapped = new LifecycleRule
        {
            Id = "both-tags-wrapped",
            Status = LifecycleRuleStatus.Enabled,
            Filter = new LifecycleFilter { And = new LifecycleRuleAndOperator { Tags = [First(), Second()] } },
            Expiration = new LifecycleRuleExpiration { Days = 30 },
        };
        await S3Fidelity.PutLifecycle(s3, bucket, wrapped);
        var stored = await Rules(s3, bucket, ["both-tags-wrapped"], budget);
        var gotTags = TagPairs(stored[0]);
        var wantTags = new[] { First(), Second() }.Select(t => (t.Key, t.Value)).Order().ToList();
        Ensure(gotTags.SequenceEqual(wantTags), $"the And filter stored tags {Py.Repr(gotTags)}, expected {Py.Repr(wantTags)}");

        // botocore's serialization of the bare rule, with the second Tag rewritten in beside the first.
        var body = $"<LifecycleConfiguration xmlns=\"{S3Fidelity.S3Namespace}\"><Rule><Expiration><Days>30</Days></Expiration><ID>both-tags-bare</ID>"
            + "<Filter><Tag><Key>retention</Key><Value>short</Value></Tag></Filter><Status>Enabled</Status></Rule></LifecycleConfiguration>";
        var second = $"<Tag><Key>{Second().Key}</Key><Value>{Second().Value}</Value></Tag>";
        Ensure(body.Split("</Tag></Filter>").Length - 1 == 1, $"unexpected serialized lifecycle body: {Py.Repr(body)}");
        body = body.Replace("</Tag></Filter>", "</Tag>" + second + "</Filter>", StringComparison.Ordinal);
        var got = await S3Fidelity.ErrorPair(() => S3Fidelity.PutLifecycleDocument(ctx, bucket, body), "the request was accepted, expected a refusal");
        Ensure(got == S3Fidelity.SchemaRefusal, $"two Tag elements outside And answered {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(S3Fidelity.SchemaRefusal)}");

        var after = await Rules(s3, bucket, ["both-tags-wrapped"], budget);
        Ensure(Py.Equal(after, stored), $"the refused put changed the stored rules to {Py.Repr(after)} from {Py.Repr(stored)}");

        await S3Fidelity.PutLifecycle(s3, bucket, new LifecycleRule
        {
            Id = "one-tag-bare",
            Status = LifecycleRuleStatus.Enabled,
            Filter = new LifecycleFilter { Tag = First() },
            Expiration = new LifecycleRuleExpiration { Days = 30 },
        });
        var lone = await Rules(s3, bucket, ["one-tag-bare"], budget);
        var wantLone = new Dictionary<string, object?> { ["Tag"] = S3Fidelity.Boto(First()) };
        Ensure(Py.Equal(lone[0]["Filter"], wantLone), $"a lone Tag filter read back as {Py.Repr(lone[0]["Filter"])}, expected {Py.Repr(wantLone)}");
    }

    private static Tag First() => S3Fidelity.LifecycleTag("retention", "short");

    private static Tag Second() => S3Fidelity.LifecycleTag("owner", "billing");

    private static List<(string, string)> TagPairs(Dictionary<string, object?> rule) =>
        [.. ((List<object?>)((Dictionary<string, object?>)((Dictionary<string, object?>)rule["Filter"]!)["And"]!)["Tags"]!)
            .Cast<Dictionary<string, object?>>().Select(t => ((string)t["Key"]!, (string)t["Value"]!)).Order()];

    /// <summary><c>_rules</c>: the bucket's lifecycle rules once their IDs equal <paramref name="wantIds"/>; raises at the deadline.</summary>
    private static async Task<List<Dictionary<string, object?>>> Rules(IAmazonS3 s3, string bucket, string[] wantIds, double budget)
    {
        var read = await S3Fidelity.PollLifecycleRules(s3, bucket, r => Ids(r).SequenceEqual(wantIds.Order(StringComparer.Ordinal)), budget);
        var rules = read as List<Dictionary<string, object?>> ?? [];
        Ensure(Ids(read).SequenceEqual(wantIds.Order(StringComparer.Ordinal)), $"lifecycle rules are {Py.Repr(rules)}, expected IDs {Py.Repr(wantIds)}");
        return rules;

        static IEnumerable<string> Ids(object? read) =>
            (read as List<Dictionary<string, object?>> ?? []).Select(r => (string)r["ID"]!).Order(StringComparer.Ordinal);
    }
}
