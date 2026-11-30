// Translated from behavioral/s3/check_s3_lcp_object_expiration_header_names_the_earliest_matching_rule.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lcp-object-expiration-header-names-the-earliest-matching-rule</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3LcpObjectExpirationHeaderNamesTheEarliestMatchingRule
{
    /// <summary>
    /// key -> index of the rule whose expiration must win for it. Every key matches the 365-day
    /// all-objects rule; logs/ and temp/ are ALSO matched by a shorter one, and the earliest expiry wins.
    /// </summary>
    private static readonly (string Key, int Winner)[] Winners = [("logs/app.log", 3), ("reports/q3.csv", 2), ("temp/scratch.bin", 5)];

    /// <summary>
    /// Each object's x-amz-expiration names its earliest matching expiration rule and computed date.
    /// The date is LastModified + Days rounded up to midnight UTC; PutObject and HeadObject must agree.
    /// Rules are sent without IDs, so the rule-id must be one GetBucketLifecycleConfiguration reveals.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lcp-object-expiration-header-names-the-earliest-matching-rule")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3LcpFidelity.MakeBucket(ctx, versioned: true);
        var cdkRules = S3LcpFidelity.CdkRules();
        await S3Fidelity.PutLifecycle(s3, bucket, cdkRules);
        var read = await S3LcpFidelity.SettledLifecycle(
            s3, bucket, r => S3LcpFidelity.IsConfig(r) && S3LcpFidelity.Rules(r).Count == cdkRules.Length, $"the six-rule configuration on {bucket}");
        var ids = S3LcpFidelity.RuleIds(read);
        Ensure(ids.Count == cdkRules.Length, $"expected six rule ids, got {Py.Repr(ids)}");

        // Barrier: the object-side evaluator lags the GET view, so wait until a fresh object is stamped
        // by the catch-all rule before grading the three keys.
        await S3LcpFidelity.AwaitStamp(s3, bucket, "barrier/");
        foreach (var (key, winner) in Winners)
        {
            var (_, putHeaders) = await S3Fidelity.WithHeaders(s3, () => s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "lifecycle probe" }));
            var putExpiration = putHeaders.GetValueOrDefault("x-amz-expiration");
            var head = await S3Fidelity.HeadWithExpiration(s3, bucket, key);
            var got = S3Fidelity.ExpirationStamp(head.Expiration);
            Ensure(got is not null, $"HeadObject on {Py.Repr(key)} carries no x-amz-expiration; every key matches a rule");
            var days = cdkRules[winner].Expiration.Days!.Value;
            (DateTime When, string Rule)? want = (S3Fidelity.MidnightAfter(head.LastModified, days), ids[winner]!);
            Ensure(
                got == want,
                $"{Py.Repr(key)} (LastModified {head.LastModified:O}) expires {S3Fidelity.ReprStamp(got)}, expected {S3Fidelity.ReprStamp(want)}: "
                + $"rule {winner} ({days} days) is the earliest matching expiration");
            Ensure(
                S3Fidelity.ExpirationStamp(putExpiration) == got,
                $"PutObject answered x-amz-expiration {Py.Repr(putExpiration)} for {Py.Repr(key)} but HeadObject answers {Py.Repr(head.Expiration)}");
        }
    }
}
