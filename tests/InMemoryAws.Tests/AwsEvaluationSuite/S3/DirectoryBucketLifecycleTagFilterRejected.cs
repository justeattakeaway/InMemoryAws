// Translated from behavioral/s3/check_directory_bucket_lifecycle_tag_filter_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-lifecycle-tag-filter-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketLifecycleTagFilterRejected
{
    /// <summary>S3 Express One Zone Availability Zone IDs; an ID names the same zone in every account.</summary>
    private static readonly Dictionary<string, string> ZoneId = new(StringComparer.Ordinal)
    {
        ["us-east-1"] = "use1-az5",
        ["us-east-2"] = "use2-az2",
        ["us-west-2"] = "usw2-az4",
        ["eu-north-1"] = "eun1-az3",
        ["ap-south-1"] = "aps1-az3",
    };

    /// <summary>
    /// A directory bucket refuses a lifecycle rule filtered by object tag, keeping the prefix-filtered
    /// rule it accepted before, and still accepts the same rule with a prefix filter afterwards.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-lifecycle-tag-filter-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3Control;
        var bucket = await S3Fidelity.ZonalDirectoryBucket(ctx, "sim2real-dbtag-", ZoneId);

        await S3Fidelity.PutLifecycle(s3, bucket, Expiry(new LifecycleFilter { Prefix = "scratch/" }));
        ctx.OnCleanup(() => FidelityContext.CaptureError(() => s3.DeleteLifecycleConfigurationAsync(bucket)));
        var kept = await S3Fidelity.StoredLifecycleRules(s3, bucket);
        var keptFilters = kept.Select(r => r["Filter"]).ToList();
        Ensure(Py.Equal(keptFilters, new List<object?> { S3Fidelity.Dict(("Prefix", "scratch/")) }), $"the prefix-filtered rule was stored as {Py.Repr(keptFilters)}");

        var got = await S3Fidelity.ErrorPair(
            () => S3Fidelity.PutLifecycle(s3, bucket, Expiry(new LifecycleFilter { Tag = new Tag { Key = "stage", Value = "temp" } })),
            "expected the lifecycle to be refused, but it succeeded");
        Ensure(
            got == ("NotImplemented", "Tag filters are not supported in S3 Express lifecycle configurations."),
            $"a tag-filtered rule on a directory bucket answered {S3Fidelity.Repr(got)}");
        var after = await S3Fidelity.StoredLifecycleRules(s3, bucket);
        Ensure(Py.Equal(after, kept), $"the refused document changed the stored rules to {Py.Repr(after)}");

        var replacement = Expiry(new LifecycleFilter { Prefix = "temp/" });
        await S3Fidelity.PutLifecycle(s3, bucket, replacement);
        var final = await S3Fidelity.StoredLifecycleRules(s3, bucket);
        var expected = S3Fidelity.BotoRules(replacement);
        Ensure(Py.Equal(final, expected), $"the replacement prefix rule was stored as {Py.Repr(final)}, not {Py.Repr(expected)}");
    }

    private static LifecycleRule Expiry(LifecycleFilter filter) => new()
    {
        Id = "short-lived",
        Status = LifecycleRuleStatus.Enabled,
        Filter = filter,
        Expiration = new LifecycleRuleExpiration { Days = 7 },
    };
}
