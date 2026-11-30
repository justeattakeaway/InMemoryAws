// Translated from behavioral/s3/check_s3_lifecycle_tag_abort_incomplete_multipart_with_a_tag_filter_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3LctFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lifecycle-tag-abort-incomplete-multipart-with-a-tag-filter-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3LifecycleTagAbortIncompleteMultipartWithATagFilterRejected
{
    /// <summary>
    /// S3's fixed message for this InvalidRequest: an in-progress multipart upload has no object tags,
    /// so no AbortIncompleteMultipartUpload rule may be scoped by one.
    /// </summary>
    private const string InvalidRequestMessage = "AbortIncompleteMultipartUpload cannot be specified with Tags.";

    /// <summary>
    /// AbortIncompleteMultipartUpload is refused InvalidRequest when its Tags sit inside And beside a
    /// Prefix. A Prefix alone under the same action is accepted, so the refusal is about the nested
    /// Tags, not about And or about the action itself.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lifecycle-tag-abort-incomplete-multipart-with-a-tag-filter-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await NewBucket(ctx);

        // Positive control first, so the refusal below is judged against a bucket that demonstrably
        // accepts the neighbouring valid document — and so "effect absent" has a state to compare to.
        var before = await PutControl(s3, bucket, Aborting("abort-prefix", PrefixFilter("uploads/")));

        // Break exactly one thing.
        var (code, message) = await Error(() => PutRules(s3, bucket, Aborting("abort-tag", AndFilter("uploads/", ShouldDelete()))));
        Ensure(code == "InvalidRequest", $"AbortIncompleteMultipartUpload with tags in its filter must be refused InvalidRequest; got {Py.Repr(code)}");
        Ensure(message == InvalidRequestMessage, $"the InvalidRequest must carry S3's own message for this refusal; got {Py.Repr(message)}");
        await AssertUntouched(s3, bucket, before);
    }

    /// <summary><c>{"ID": id, "Status": "Enabled", "Filter": filter, "AbortIncompleteMultipartUpload": {"DaysAfterInitiation": 5}}</c>.</summary>
    private static LifecycleRule Aborting(string id, LifecycleFilter filter) => new()
    {
        Id = id,
        Status = LifecycleRuleStatus.Enabled,
        Filter = filter,
        AbortIncompleteMultipartUpload = new LifecycleRuleAbortIncompleteMultipartUpload { DaysAfterInitiation = 5 },
    };
}
