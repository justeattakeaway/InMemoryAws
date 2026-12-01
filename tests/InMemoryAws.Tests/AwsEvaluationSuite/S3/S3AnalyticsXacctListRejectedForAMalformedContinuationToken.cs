// Translated from behavioral/s3/check_s3_analytics_xacct_list_rejected_for_a_malformed_continuation_token.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-analytics-xacct-list-rejected-for-a-malformed-continuation-token</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3AnalyticsXacctListRejectedForAMalformedContinuationToken
{
    /// <summary>The foreign account the export declares.</summary>
    private static readonly string Foreign = new('1', 12);

    /// <summary>The exact message S3 returns with MalformedContinuationToken on this operation.</summary>
    private const string BadTokenMessage = "The continuation-token you provided invalid.";

    /// <summary>
    /// A ContinuationToken that S3 never issued is MalformedContinuationToken, not an empty page.
    /// An emulator that answers a garbage token with an empty last page makes a corrupted hand-rolled
    /// walk terminate cleanly and report "no cross-account exports" instead of failing loudly.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-analytics-xacct-list-rejected-for-a-malformed-continuation-token")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-ana-");
        await S3Fidelity.PutAnalytics(s3, bucket, S3Fidelity.AnalyticsExport("Present", S3Fidelity.AnalyticsDestinationArn("tok"), account: Foreign));

        var error = await S3Fidelity.Error(
            () => S3Fidelity.ListAnalyticsPage(s3, bucket, "not-a-token-s3-issued"),
            "the call SUCCEEDED where real AWS rejects it");
        Ensure(
            (error.Code, error.Message) == ("MalformedContinuationToken", BadTokenMessage),
            "a ContinuationToken S3 never issued must be rejected MalformedContinuationToken with its " +
            $"exact message, not answered with an empty page; got {Py.Repr((error.Code, error.Message))}");

        // Positive control: the same list without a token answers with the one configuration.
        var ids = await S3Fidelity.AnalyticsIds(s3, bucket);
        Ensure(ids.SequenceEqual(["Present"]), $"the control list without a token must return the configuration; got {Py.Repr(ids)}");
    }
}
