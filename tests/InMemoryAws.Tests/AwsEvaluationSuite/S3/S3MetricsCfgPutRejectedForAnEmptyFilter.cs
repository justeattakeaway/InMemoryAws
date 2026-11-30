// Translated from behavioral/s3/check_s3_metrics_cfg_put_rejected_for_an_empty_filter.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-metrics-cfg-put-rejected-for-an-empty-filter</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3MetricsCfgPutRejectedForAnEmptyFilter
{
    /// <summary>
    /// A Filter with no member at all is MalformedXML, and a rejected re-put under an id that
    /// already holds a configuration leaves that document byte-for-byte untouched — there is no write
    /// at all, not a merge gone wrong.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-metrics-cfg-put-rejected-for-an-empty-filter")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-met-");
        await S3Fidelity.PutMetrics(s3, bucket, S3Fidelity.Metrics("Existing", S3Fidelity.MetricsPrefix("keep/")));
        var before = await S3Fidelity.GetMetrics(s3, bucket, "Existing");
        Ensure(
            Py.Equal(before, S3Fidelity.Dict(("Id", "Existing"), ("Filter", S3Fidelity.Dict(("Prefix", "keep/"))))),
            "setup must land the prefix filter before a rejected re-put can be shown not to disturb it; " +
            $"the first write read back as {Py.Repr(before)}");
        // Break exactly one thing: re-put the SAME id with an empty Filter member, sent as written because
        // the .NET SDK writes no Filter element for a filter with no predicate.
        var error = await S3Fidelity.PutMetricsRaw(ctx, bucket, "Existing", "")
            ?? throw Fail("the call succeeded; real AWS rejects it, so there is no error to read");
        Ensure(
            error.Code == "MalformedXML",
            $"a Filter with no member must be rejected MalformedXML; got {Py.Repr(error.Code)}. Accepting it puts a " +
            "`Filter: {}` document into the account, which is precisely what makes a whole-bucket " +
            "configuration read as filtered");
        Ensure(
            error.Message == MalformedXmlMessage,
            $"the MalformedXML refusal must carry the exact message {Py.Repr(MalformedXmlMessage)}; " +
            $"got {Py.Repr(error.Message)}");
        var after = await S3Fidelity.GetMetrics(s3, bucket, "Existing");
        Ensure(
            Py.Equal(after, before),
            "a rejected put is not a partial write: the existing document under the same id must come " +
            $"back byte-for-byte unchanged at {Py.Repr(before)}; it now reads {Py.Repr(after)}");
        var ids = await S3Fidelity.MetricsIds(s3, bucket);
        Ensure(
            ids.SequenceEqual(["Existing"]),
            "the rejected put must neither add nor remove a configuration: the bucket should still list " +
            $"exactly ['Existing']; it lists {Py.Repr(ids)}");
        // Restore, with the identical call now succeeding: the correctly-spelled edit (member omitted,
        // not an empty Filter) still replaces the document after the rejected attempt, so the rejection
        // left no residue that would corrupt or block the next legitimate write.
        await S3Fidelity.PutMetrics(s3, bucket, S3Fidelity.Metrics("Existing"));
        var restored = await S3Fidelity.GetMetrics(s3, bucket, "Existing");
        Ensure(
            Py.Equal(restored, S3Fidelity.Dict(("Id", "Existing"))),
            "the correctly-spelled edit (no Filter member) must still succeed and replace the prefix " +
            $"filter after the rejected empty-Filter attempt; got {Py.Repr(restored)}");
    }

    /// <summary>The exact message real AWS returns with this refusal.</summary>
    private const string MalformedXmlMessage = "The XML you provided was not well-formed or did not validate against our published schema";
}
