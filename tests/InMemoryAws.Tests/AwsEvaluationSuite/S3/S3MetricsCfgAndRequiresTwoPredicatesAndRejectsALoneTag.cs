// Translated from behavioral/s3/check_s3_metrics_cfg_and_requires_two_predicates_and_rejects_a_lone_tag.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-metrics-cfg-and-requires-two-predicates-and-rejects-a-lone-tag</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3MetricsCfgAndRequiresTwoPredicatesAndRejectsALoneTag
{
    /// <summary>
    /// Filter.And needs at least TWO predicates: prefix-plus-one-tag is legal, one tag alone is not.
    /// The Smithy model allows a lone-tag And; S3 rejects it MalformedXML and stores nothing.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-metrics-cfg-and-requires-two-predicates-and-rejects-a-lone-tag")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-met-");
        // Break exactly one thing: remove the prefix from an And that is otherwise the accepted control.
        // The controls below show the rule is on the predicate count, not the tag count.
        var error = await S3Fidelity.Error(
            () => S3Fidelity.PutMetrics(s3, bucket, S3Fidelity.Metrics("LoneTagAnd", S3Fidelity.MetricsAnd(null, Tag))),
            "the call succeeded where real AWS rejects it");
        Ensure(
            error.Code == "MalformedXML",
            $"an And filter carrying a single predicate must be rejected MalformedXML; got {Py.Repr(error.Code)}. " +
            "Accepting it stores a filter shape real AWS would never have created, and the model alone " +
            "does not forbid it");
        Ensure(
            error.Message == MalformedXmlMessage,
            $"MalformedXML must carry S3's own message; got {Py.Repr(error.Message)}");
        var ids = await S3Fidelity.MetricsIds(s3, bucket);
        Ensure(
            ids.Count == 0,
            "the effect must be absent: the rejected put must have stored nothing, so the bucket should " +
            $"list no configurations; it lists {Py.Repr(ids)}");

        // Control A: the SAME single tag, with a prefix beside it — two predicates, so it is legal.
        await S3Fidelity.PutMetrics(s3, bucket, S3Fidelity.Metrics("PrefixAndOneTag", S3Fidelity.MetricsAnd("p/", Tag)));
        var stored = await S3Fidelity.GetMetrics(s3, bucket, "PrefixAndOneTag");
        var wantA = S3Fidelity.Dict(("And", S3Fidelity.Dict(("Prefix", "p/"), ("Tags", new List<object?> { S3Fidelity.TagDict(Tag.Key, Tag.Value) }))));
        Ensure(
            Py.Equal(stored.GetValueOrDefault("Filter"), wantA),
            "a prefix plus one tag is two predicates and must be accepted and round-trip verbatim; got " +
            $"{Py.Repr(stored)} — this control is what proves the rejection above is about the predicate COUNT " +
            "and not about single-element tag lists");

        // Control B: two tags and no prefix — also two predicates, also legal.
        await S3Fidelity.PutMetrics(s3, bucket, S3Fidelity.Metrics("TwoTagsNoPrefix", S3Fidelity.MetricsAnd(null, Tag, Second)));
        var stored2 = await S3Fidelity.GetMetrics(s3, bucket, "TwoTagsNoPrefix");
        var wantB = S3Fidelity.Dict(("And", S3Fidelity.Dict(("Tags", new List<object?> { S3Fidelity.TagDict(Tag.Key, Tag.Value), S3Fidelity.TagDict(Second.Key, Second.Value) }))));
        Ensure(
            Py.Equal(stored2.GetValueOrDefault("Filter"), wantB),
            $"two tags with no prefix is two predicates and must be accepted; got {Py.Repr(stored2)}");
        ids = await S3Fidelity.MetricsIds(s3, bucket);
        Ensure(
            ids.SequenceEqual(["PrefixAndOneTag", "TwoTagsNoPrefix"]),
            "exactly the two legal configurations must be stored and the rejected one must be absent; " +
            $"the bucket lists {Py.Repr(ids)}");
    }

    private static readonly (string Key, string Value) Tag = ("priority", "high");

    private static readonly (string Key, string Value) Second = ("team", "core");

    /// <summary>The exact message real AWS returns with this refusal.</summary>
    private const string MalformedXmlMessage = "The XML you provided was not well-formed or did not validate against our published schema";
}
