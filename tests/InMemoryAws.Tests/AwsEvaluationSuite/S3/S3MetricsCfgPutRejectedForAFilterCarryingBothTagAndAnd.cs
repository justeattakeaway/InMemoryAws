// Translated from behavioral/s3/check_s3_metrics_cfg_put_rejected_for_a_filter_carrying_both_tag_and_and.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-metrics-cfg-put-rejected-for-a-filter-carrying-both-tag-and-and</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3MetricsCfgPutRejectedForAFilterCarryingBothTagAndAnd
{
    /// <summary>
    /// MetricsFilter is a UNION: Prefix, Tag and And are mutually exclusive, and two at once is MalformedXML.
    /// The Smithy model allows a document setting two members at once; only the service forbids it, and
    /// an emulator that accepts it stores a configuration whose scope is undefined.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-metrics-cfg-put-rejected-for-a-filter-carrying-both-tag-and-and")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-met-");
        // Break exactly one thing: add an And beside a Tag that is otherwise the accepted control. The
        // .NET SDK's MetricsFilter holds one predicate, so the document goes out as written.
        var error = await S3Fidelity.PutMetricsRaw(
            ctx,
            bucket,
            "BothMembers",
            "<Tag><Key>priority</Key><Value>high</Value></Tag>"
            + "<And><Prefix>p/</Prefix><Tag><Key>team</Key><Value>core</Value></Tag></And>")
            ?? throw Fail("the call succeeded where real AWS rejects it");
        Ensure(
            error.Code == "MalformedXML",
            $"a filter setting both Tag and And must be rejected MalformedXML; got {Py.Repr(error.Code)}. Accepting it " +
            "stores a configuration whose scope is undefined and which a tag predicate then " +
            "counts as tag-filtered");
        Ensure(
            error.Message == MalformedXmlMessage,
            $"the MalformedXML refusal must carry the exact message {Py.Repr(MalformedXmlMessage)}; got {Py.Repr(error.Message)}");
        var ids = await S3Fidelity.MetricsIds(s3, bucket);
        Ensure(
            ids.Count == 0,
            "the effect must be absent: the rejected put must have stored nothing, so the bucket should " +
            $"list no configurations; it lists {Py.Repr(ids)}");
        // Positive control in the same file: the same tag ALONE is accepted and round-trips.
        await S3Fidelity.PutMetrics(s3, bucket, S3Fidelity.Metrics("TagOnly", S3Fidelity.MetricsTag("priority", "high")));
        var stored = await S3Fidelity.GetMetrics(s3, bucket, "TagOnly");
        Ensure(
            Py.Equal(stored.GetValueOrDefault("Filter"), S3Fidelity.Dict(("Tag", S3Fidelity.TagDict("priority", "high")))),
            "the control put with exactly one filter member must be accepted and round-trip as " +
            $"{{'Tag': {{'Key': 'priority', 'Value': 'high'}}}}; got {Py.Repr(stored)} — without it the rejection above is satisfied by an " +
            "emulator that refuses every filter");
        ids = await S3Fidelity.MetricsIds(s3, bucket);
        Ensure(ids.SequenceEqual(["TagOnly"]), $"exactly the control configuration must be stored; the bucket lists {Py.Repr(ids)}");
    }

    /// <summary>The exact message real AWS returns with this refusal.</summary>
    private const string MalformedXmlMessage = "The XML you provided was not well-formed or did not validate against our published schema";
}
