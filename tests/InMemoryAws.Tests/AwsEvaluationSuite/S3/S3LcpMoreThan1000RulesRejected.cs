// Translated from behavioral/s3/check_s3_lcp_more_than_1000_rules_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lcp-more-than-1000-rules-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3LcpMoreThan1000RulesRejected
{
    /// <summary>
    /// Submission order for the 1000-rule positive control: descending, so it disagrees with the
    /// ascending alphabetical order of the IDs themselves.
    /// </summary>
    private static readonly int[] Descending = [.. Enumerable.Range(0, 1000).Reverse()];

    /// <summary>
    /// 1000 rules land in their submitted order, not sorted by ID; 1001 are refused MalformedXML. The
    /// documented ceiling, one past it, with the at-ceiling configuration as the positive control,
    /// submitted out of ID order; the refusal must leave that order untouched too.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lcp-more-than-1000-rules-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3LcpFidelity.MakeBucket(ctx);

        await S3Fidelity.PutLifecycle(s3, bucket, Rules(Descending));
        var read = await S3LcpFidelity.SettledLifecycle(
            s3, bucket, r => S3LcpFidelity.IsConfig(r) && S3LcpFidelity.Rules(r).Count == 1000, $"the 1000-rule configuration on {bucket}", streak: 3);
        Ensure(
            S3LcpFidelity.RuleIds(read).SequenceEqual(Descending.Select(Id)),
            "the 1000-rule configuration, submitted in descending order, must read back in that same "
            + $"order rather than sorted by ID; first ids {Py.Repr(S3LcpFidelity.RuleIds(read).Take(3).ToList())}");

        var error = await S3LcpFidelity.Error(
            () => S3Fidelity.PutLifecycle(s3, bucket, Rules([1000, .. Descending])),
            "the call succeeded; real AWS rejects it, so there is no error code");
        Ensure(error == S3Fidelity.SchemaRefusal, $"1001 rules: expected ('MalformedXML', {Py.Repr(S3Fidelity.SchemaRefusalMessage)}), got {S3Fidelity.Repr(error)}");

        var after = await S3LcpFidelity.AfterRefusal(s3, bucket);
        Ensure(
            Py.Equal(S3LcpFidelity.Rules(after), S3LcpFidelity.Rules(read)),
            "the refused 1001-rule PUT must leave the stored 1000-rule document, and its order, "
            + $"untouched; it was {Py.Repr(S3LcpFidelity.Rules(read))} and is now {Py.Repr(S3LcpFidelity.Rules(after))}");
    }

    private static string Id(int i) => $"r{i:D4}";

    private static LifecycleRule[] Rules(IEnumerable<int> ids) => [.. ids.Select(i => S3LcpFidelity.Expiring(Id(i), $"p{i:D4}/", 3))];
}
