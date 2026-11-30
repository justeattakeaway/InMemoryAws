// Translated from behavioral/s3/check_s3_lifecycle_tag_expired_object_delete_marker_with_a_tag_filter_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3LctFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lifecycle-tag-expired-object-delete-marker-with-a-tag-filter-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3LifecycleTagExpiredObjectDeleteMarkerWithATagFilterRejected
{
    /// <summary>
    /// ExpiredObjectDeleteMarker is refused InvalidRequest even when its Tag is nested inside And. A
    /// delete marker carries no tags, so S3 refuses the combination even where the Tag sits beside a
    /// Prefix, inside And, that alone would be valid; the control is that same action under a bare Prefix.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lifecycle-tag-expired-object-delete-marker-with-a-tag-filter-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await NewBucket(ctx, "s3-lifecycle-tag-expired-object-delete-marker-with-a-tag-filter-rejected");

        // Positive control first, so the refusal below is judged against a bucket that demonstrably
        // accepts the neighbouring valid document — and so "effect absent" has a state to compare to.
        var before = await PutControl(s3, bucket, MarkerRule("eodm-prefix", PrefixFilter("markers/")));

        // Break exactly one thing: nest the same tag inside And, beside a Prefix that alone is valid.
        var detail = await Error(
            () => PutRules(s3, bucket, MarkerRule("eodm-tag-and-prefix", AndFilter("markers/", ShouldDelete()))),
            "the call succeeded; real AWS rejects it, so there is no error code");
        Ensure(
            detail == ("InvalidRequest", "ExpiredObjectDeleteMarker cannot be specified with Tags."),
            "ExpiredObjectDeleteMarker with And.Tags must be refused InvalidRequest with that message; "
            + $"got {S3Fidelity.Repr(detail)}");
        await AssertUntouched(s3, bucket, before);
    }

    /// <summary><c>{"ID": id, "Status": "Enabled", "Filter": filter, "Expiration": {"ExpiredObjectDeleteMarker": True}}</c>.</summary>
    private static LifecycleRule MarkerRule(string id, LifecycleFilter filter) => new()
    {
        Id = id,
        Status = LifecycleRuleStatus.Enabled,
        Filter = filter,
        Expiration = new LifecycleRuleExpiration { ExpiredObjectDeleteMarker = true },
    };
}
