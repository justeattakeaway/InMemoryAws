// Translated from behavioral/s3/check_s3_analytics_xacct_put_rejected_for_a_filter_with_both_prefix_and_tag.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-analytics-xacct-put-rejected-for-a-filter-with-both-prefix-and-tag</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3AnalyticsXacctPutRejectedForAFilterWithBothPrefixAndTag
{
    /// <summary>The foreign account the export declares.</summary>
    private static readonly string Foreign = new('1', 12);

    /// <summary>The exact message real AWS returns for a schema-invalid Filter document.</summary>
    private const string MalformedXmlMessage = "The XML you provided was not well-formed or did not validate against our published schema";

    /// <summary>
    /// A reput carrying both Prefix and Tag at the Filter's top level is MalformedXML and leaves the
    /// existing configuration under that Id untouched; nesting the same two predicates under And is
    /// accepted and replaces it.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-analytics-xacct-put-rejected-for-a-filter-with-both-prefix-and-tag")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-ana-");
        var dest = S3Fidelity.AnalyticsDestinationArn("flt");

        // Positive control: a valid Prefix-only export lands under "Target".
        var originalConfiguration = S3Fidelity.AnalyticsExport("Target", dest, account: Foreign, filter: S3Fidelity.AnalyticsPrefixFilter("logs/"));
        var original = S3Fidelity.Boto(originalConfiguration);
        await S3Fidelity.PutAnalytics(s3, bucket, originalConfiguration);
        var before = (await S3Fidelity.AnalyticsConfigs(s3, bucket)).Select(S3Fidelity.Boto).ToList();
        Ensure(Py.Equal(before, new[] { original }), $"the control write must land before the break is meaningful; got {Py.Repr(before)}");

        // Break exactly one thing: reput the same Id with Prefix and Tag side by side, no And. The SDK's
        // filter holds one predicate, so the document goes as written.
        var error = await S3Fidelity.PutAnalyticsRaw(
            ctx, bucket, "Target",
            S3Fidelity.AnalyticsXml(originalConfiguration, filterXml: "<Prefix>logs/</Prefix><Tag><Key>team</Key><Value>analytics</Value></Tag>"))
            ?? throw Fail("the call SUCCEEDED where real AWS rejects it");
        Ensure(
            (error.Code, error.Message) == ("MalformedXML", MalformedXmlMessage),
            "a Filter with both Prefix and Tag at the top level must be rejected with " +
            $"('MalformedXML', {Py.Repr(MalformedXmlMessage)}); got {Py.Repr((error.Code, error.Message))}");

        // Effect absent: the rejected reput must not have touched the existing configuration.
        var after = (await S3Fidelity.AnalyticsConfigs(s3, bucket)).Select(S3Fidelity.Boto).ToList();
        Ensure(Py.Equal(after, before), $"the rejected reput changed the stored configuration from {Py.Repr(before)} to {Py.Repr(after)}");

        // Restore: the identical two predicates, nested under And, are accepted and replace it.
        var filt = S3Fidelity.AnalyticsAndFilter("logs/", ("team", "analytics"));
        await S3Fidelity.PutAnalytics(s3, bucket, S3Fidelity.AnalyticsExport("Target", dest, account: Foreign, filter: filt));
        var listed = (await S3Fidelity.AnalyticsConfigs(s3, bucket)).Select(S3Fidelity.Boto).ToList();
        Ensure(
            Py.Equal(listed.Select(c => (c["Id"], c.GetValueOrDefault("Filter"))).ToList(), new[] { ((object?)"Target", (object?)S3Fidelity.Boto(filt)) }),
            $"the restoring reput with both predicates under And must replace the filter; got {Py.Repr(listed)}");
    }
}
