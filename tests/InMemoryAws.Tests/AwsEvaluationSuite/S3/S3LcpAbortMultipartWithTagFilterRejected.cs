// Translated from behavioral/s3/check_s3_lcp_abort_multipart_with_tag_filter_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lcp-abort-multipart-with-tag-filter-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3LcpAbortMultipartWithTagFilterRejected
{
    private const string Check = "s3-lcp-abort-multipart-with-tag-filter-rejected";
    private const string ErrorMessage = "AbortIncompleteMultipartUpload cannot be specified with Tags.";

    /// <summary>
    /// A rule list mixing a valid rule with a Tag-filtered AbortIncompleteMultipartUpload rule is
    /// refused InvalidRequest as ONE unit: the valid rule submitted alongside the broken one never
    /// lands either, and the bucket's existing configuration survives untouched.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lcp-abort-multipart-with-tag-filter-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3LcpFidelity.MakeBucket(ctx, Check);

        // Positive control: a valid configuration lands and settles, so the refusal below is about the
        // one broken rule and not about the bucket or the API.
        var before = await S3LcpFidelity.PutControl(s3, bucket, [S3LcpFidelity.KeepControl()]);

        var (code, message) = await S3LcpFidelity.Error(
            () => S3Fidelity.PutLifecycle(s3, bucket, S3LcpFidelity.Expiring("also-valid", "other/", 10), Bad()),
            "the call succeeded; real AWS rejects it, so there is no error code");
        Ensure(
            (code, message) == ("InvalidRequest", ErrorMessage),
            "a rule list mixing a valid rule with a Tag-filtered AbortIncompleteMultipartUpload rule: "
            + $"expected ('InvalidRequest', {Py.Repr(ErrorMessage)}), got {S3Fidelity.Repr((code, message))}");

        // Effect absent for BOTH submitted rules: the whole document is validated as one unit before
        // anything is stored.
        await S3LcpFidelity.AssertUnchanged(s3, bucket, before);
    }

    private static LifecycleRule Bad() => new()
    {
        Id = "abort",
        Status = LifecycleRuleStatus.Enabled,
        Filter = new LifecycleFilter { Tag = S3Fidelity.LifecycleTag("tier", "scratch") },
        AbortIncompleteMultipartUpload = new LifecycleRuleAbortIncompleteMultipartUpload { DaysAfterInitiation = 7 },
    };
}
