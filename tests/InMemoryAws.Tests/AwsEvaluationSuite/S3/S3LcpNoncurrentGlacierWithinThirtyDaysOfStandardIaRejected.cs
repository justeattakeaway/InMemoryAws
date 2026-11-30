// Translated from behavioral/s3/check_s3_lcp_noncurrent_glacier_within_thirty_days_of_standard_ia_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lcp-noncurrent-glacier-within-thirty-days-of-standard-ia-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3LcpNoncurrentGlacierWithinThirtyDaysOfStandardIaRejected
{
    private const string Check = "s3-lcp-noncurrent-glacier-within-thirty-days-of-standard-ia-rejected";
    private const string BadMessage =
        "'NoncurrentDays' in the 'NoncurrentVersionTransition' action for StorageClass 'GLACIER' for "
        + "filter '(prefix=tiered/)' must be 30 days more than 'filter '(prefix=tiered/)'' in the "
        + "'NoncurrentVersionTransition' action for StorageClass 'STANDARD_IA'";

    /// <summary>
    /// A noncurrent-version GLACIER transition under 30 days after its STANDARD_IA one is
    /// InvalidArgument. STANDARD_IA's 30-day minimum applies to noncurrent versions too, and the
    /// refused PUT leaves the stored rules unchanged.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lcp-noncurrent-glacier-within-thirty-days-of-standard-ia-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3LcpFidelity.MakeBucket(ctx, Check, "sim2real-lcp-nc-");
        await s3.PutBucketVersioningAsync(new PutBucketVersioningRequest { BucketName = bucket, VersioningConfig = new S3BucketVersioningConfig { Status = VersionStatus.Enabled } });

        // Positive control: the same rule with a 30-day gap lands and reads back.
        var control = S3Fidelity.NoncurrentTransitionRule("noncurrent-ia-30-glacier-60", "tiered/", [(30, "STANDARD_IA"), (60, "GLACIER")]);
        var want = Canon([S3Fidelity.Boto(control)]);
        await S3Fidelity.PutLifecycle(s3, bucket, control);
        var before = await S3LcpFidelity.SettledLifecycle(
            s3, bucket, r => S3LcpFidelity.IsConfig(r) && Py.Equal(Canon(S3LcpFidelity.Rules(r)), want), $"the control configuration on {bucket}");
        Ensure(Py.Equal(Canon(S3LcpFidelity.Rules(before)), want), $"the 30-day-gap noncurrent rule read back as {Py.Repr(S3LcpFidelity.Rules(before))}");

        // The ONE thing broken relative to the control: GLACIER only 10 days after STANDARD_IA.
        var got = await S3LcpFidelity.Error(
            () => S3Fidelity.PutLifecycle(s3, bucket, S3Fidelity.NoncurrentTransitionRule("noncurrent-ia-30-glacier-40", "tiered/", [(30, "STANDARD_IA"), (40, "GLACIER")])),
            "the call succeeded; real AWS rejects it, so there is no error");
        Ensure(
            got == ("InvalidArgument", BadMessage),
            $"NoncurrentDays STANDARD_IA@30 -> GLACIER@40 must be refused ('InvalidArgument', {Py.Repr(BadMessage)}); got {S3Fidelity.Repr(got)}");

        // Effect absent: the refused write replaced nothing.
        var after = await S3LcpFidelity.AfterRefusal(s3, bucket);
        Ensure(
            Py.Equal(Canon(S3LcpFidelity.Rules(after)), want),
            $"the refused PUT changed the stored rules from {Py.Repr(S3LcpFidelity.Rules(before))} to {Py.Repr(S3LcpFidelity.Rules(after))}");
    }

    /// <summary><c>_canon(rules)</c>: ID, Status, Filter and noncurrent transitions sorted by day, rules sorted by ID.</summary>
    private static List<Dictionary<string, object?>> Canon(IEnumerable<Dictionary<string, object?>> rules) =>
    [
        .. rules.Select(r => new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["ID"] = r["ID"],
            ["Status"] = r["Status"],
            ["Filter"] = r.GetValueOrDefault("Filter"),
            ["NoncurrentVersionTransitions"] = ((List<Dictionary<string, object?>>?)r.GetValueOrDefault("NoncurrentVersionTransitions") ?? [])
                .OrderBy(t => (int)t["NoncurrentDays"]!).ToList(),
        }).OrderBy(r => (string)r["ID"]!, StringComparer.Ordinal),
    ];
}
