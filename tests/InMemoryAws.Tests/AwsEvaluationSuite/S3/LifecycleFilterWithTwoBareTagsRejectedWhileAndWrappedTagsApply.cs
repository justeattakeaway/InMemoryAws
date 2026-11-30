// Translated from behavioral/s3/check_lifecycle_filter_with_two_bare_tags_rejected_while_and_wrapped_tags_apply.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.lifecycle-filter-with-two-bare-tags-rejected-while-and-wrapped-tags-apply</summary>
/// <remarks>
/// The check swaps the request body for a hand-written document in a botocore hook; the port sends
/// the same document with <see cref="S3Fidelity.PutLifecycleDocument"/>.
/// </remarks>
[Category("AwsEvaluationSuite")]
public sealed class LifecycleFilterWithTwoBareTagsRejectedWhileAndWrappedTagsApply
{
    private const string Check = "lifecycle-filter-with-two-bare-tags-rejected-while-and-wrapped-tags-apply";
    private static readonly (string Key, string Value)[] Tags = [("tier", "cold"), ("owner", "batch")];

    /// <summary>
    /// Two Tag elements placed directly in a lifecycle Filter are refused as MalformedXML; the
    /// same two tags wrapped in And are accepted and read back as one And predicate of both tags.
    /// </summary>
    [Test]
    [DisplayName("s3.lifecycle-filter-with-two-bare-tags-rejected-while-and-wrapped-tags-apply")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-lcbt-");

        // The legal neighbour, sent through the same raw-document path as the refused one.
        await S3Fidelity.PutLifecycleDocument(ctx, bucket, Document("wrapped", $"<And>{TagXml()}</And>"));
        var budget = WaitBudget(ctx, 300.0);
        var read = await S3Fidelity.PollLifecycleRules(
            s3, bucket, r => r is List<Dictionary<string, object?>> rules && rules.Select(x => x.GetValueOrDefault("ID")).SequenceEqual(["wrapped"]), budget);
        if (read is not List<Dictionary<string, object?>> stored || !stored.Select(x => x.GetValueOrDefault("ID")).SequenceEqual(["wrapped"]))
        {
            throw Fail($"the And-wrapped rule never became readable; last read {Py.Repr(read is string ? null : read)}");
        }

        var wrapped = stored[0];
        var filter = (Dictionary<string, object?>)wrapped["Filter"]!;
        Ensure(!filter.ContainsKey("Tag"), $"two tags must not read back as a lone Tag: {Py.Repr(wrapped)}");
        var and = (Dictionary<string, object?>)filter["And"]!;
        var gotTags = ((List<object?>)and["Tags"]!).Cast<Dictionary<string, object?>>().Select(t => ((string)t["Key"]!, (string)t["Value"]!)).Order().ToList();
        Ensure(gotTags.SequenceEqual(Tags.Order()), $"the And predicate read back tags {Py.Repr(gotTags)}");
        Ensure(and.GetValueOrDefault("Prefix") is null or "", $"no prefix was sent, yet the And predicate reads {Py.Repr(and)}");

        var (code, message) = await S3Fidelity.ErrorPair(() => S3Fidelity.PutLifecycleDocument(ctx, bucket, Document("bare", TagXml())), "the document was accepted; it should have been refused");
        Ensure((code, message) == S3Fidelity.SchemaRefusal, $"two bare Tag elements in one Filter answered {S3Fidelity.Repr((code, message))}");

        var after = await S3Fidelity.LifecycleRulesOrCode(s3, bucket);
        Ensure(Py.Equal(after, stored), $"the refused document changed the stored rules: {Py.Repr(after)}");
    }

    private static string TagXml() => string.Concat(Tags.Select(t => $"<Tag><Key>{t.Key}</Key><Value>{t.Value}</Value></Tag>"));

    /// <summary>A one-rule lifecycle document whose Filter holds <paramref name="filterBody"/> verbatim.</summary>
    private static string Document(string ruleId, string filterBody) =>
        $"<?xml version=\"1.0\" encoding=\"UTF-8\"?><LifecycleConfiguration xmlns=\"{S3Fidelity.S3Namespace}\"><Rule>"
        + $"<ID>{ruleId}</ID><Filter>{filterBody}</Filter><Status>Enabled</Status>"
        + "<Expiration><Days>3</Days></Expiration></Rule></LifecycleConfiguration>";

    private static double WaitBudget(FidelityContext ctx, double cap) => Math.Max(20.0, Math.Min(cap, ctx.TimeLeftSeconds - 45.0));
}
