// Translated from behavioral/s3/check_s3_lcp_expired_object_delete_marker_with_tag_filter_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lcp-expired-object-delete-marker-with-tag-filter-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3LcpExpiredObjectDeleteMarkerWithTagFilterRejected
{
    private const string Check = "s3-lcp-expired-object-delete-marker-with-tag-filter-rejected";

    /// <summary>
    /// ExpiredObjectDeleteMarker under a bare Tag filter is refused InvalidRequest with its exact
    /// message. Delete markers carry no tags, so the refusal applies to a lone Filter.Tag predicate as
    /// much as to one nested inside And, and the existing configuration must survive the refused write.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lcp-expired-object-delete-marker-with-tag-filter-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3LcpFidelity.MakeBucket(ctx, Check);

        // Positive control: a valid configuration lands and settles, so the refusal below is about the
        // one broken field and not about the bucket or the API.
        var before = await S3LcpFidelity.PutControl(s3, bucket, [S3LcpFidelity.KeepControl()]);

        // The ONE thing broken: a bare Tag filter, with no Prefix and no And wrapper.
        var (code, message) = await S3LcpFidelity.Error(
            () => S3Fidelity.PutLifecycle(s3, bucket, new LifecycleRule
            {
                Id = "eodm",
                Status = LifecycleRuleStatus.Enabled,
                Filter = new LifecycleFilter { Tag = S3Fidelity.LifecycleTag("tier", "scratch") },
                Expiration = new LifecycleRuleExpiration { ExpiredObjectDeleteMarker = true },
            }),
            "the call succeeded; real AWS rejects it, so there is no error code");
        Ensure(
            (code, message) == ("InvalidRequest", "ExpiredObjectDeleteMarker cannot be specified with Tags."),
            "ExpiredObjectDeleteMarker cannot be combined with a bare Filter.Tag: "
            + "expected ('InvalidRequest', 'ExpiredObjectDeleteMarker cannot be specified with Tags.'), "
            + $"got {S3Fidelity.Repr((code, message))}");

        // Effect absent: the refused write replaced nothing.
        await S3LcpFidelity.AssertUnchanged(s3, bucket, before);
    }
}
