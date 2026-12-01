// Translated from behavioral/s3/check_directory_bucket_lifecycle_and_filter_with_inverted_size_bounds_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-lifecycle-and-filter-with-inverted-size-bounds-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketLifecycleAndFilterWithInvertedSizeBoundsRejected
{
    /// <summary>
    /// A directory bucket lifecycle filter ANDs a key prefix with ObjectSizeGreaterThan and
    /// ObjectSizeLessThan; an ObjectSizeLessThan below ObjectSizeGreaterThan is refused, keeping the
    /// stored rule.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-lifecycle-and-filter-with-inverted-size-bounds-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var control = ctx.S3Control;
        var (bucket, _) = await S3Fidelity.FirstZoneDirectoryBucket(ctx, "sim2real-lcand-");

        await S3Fidelity.PutLifecycle(control, bucket, Rule("mid-sized-reports", 1024, 2048));
        ctx.OnCleanup(() => FidelityContext.CaptureError(() => control.DeleteLifecycleConfigurationAsync(bucket)));
        var want = new List<object?>
        {
            new List<object?>
            {
                "mid-sized-reports",
                S3Fidelity.Dict(("And", S3Fidelity.Dict(("Prefix", "reports/"), ("ObjectSizeGreaterThan", 1024L), ("ObjectSizeLessThan", 2048L)))),
            },
        };
        var first = await Stored(control, bucket);
        Ensure(Py.Equal(first, want), $"the stored And filter reads back as {Py.Repr(first)}, expected {Py.Repr(want)}");

        var got = await S3Fidelity.ErrorPair(
            () => S3Fidelity.PutLifecycle(control, bucket, Rule("inverted", 2048, 1024)),
            "the call was expected to be refused but succeeded");
        Ensure(
            got == ("InvalidRequest", "'ObjectSizeLessThan' has to be a value greater than 'ObjectSizeGreaterThan'."),
            $"an And filter with ObjectSizeGreaterThan 2048 and ObjectSizeLessThan 1024 gave {S3Fidelity.Repr(got)}");

        var after = await Stored(control, bucket);
        Ensure(Py.Equal(after, want), $"after the refused put the stored rules are {Py.Repr(after)}, not {Py.Repr(want)}");
    }

    private static LifecycleRule Rule(string id, long above, long below) => new()
    {
        Id = id,
        Status = LifecycleRuleStatus.Enabled,
        Expiration = new LifecycleRuleExpiration { Days = 30 },
        Filter = new LifecycleFilter
        {
            And = new LifecycleRuleAndOperator { Prefix = "reports/", ObjectSizeGreaterThan = above, ObjectSizeLessThan = below },
        },
    };

    /// <summary><c>_stored</c>: <c>[(r["ID"], r["Filter"]) for r in rules]</c>.</summary>
    private static async Task<List<object?>> Stored(IAmazonS3 s3, string bucket) =>
        [.. (await S3Fidelity.StoredLifecycleRules(s3, bucket)).Select(r => (object?)new List<object?> { r["ID"], r["Filter"] })];
}
