// Translated from behavioral/s3/check_directory_bucket_lifecycle_put_stores_two_rules_in_one_call.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-lifecycle-put-stores-two-rules-in-one-call</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketLifecyclePutStoresTwoRulesInOneCall
{
    /// <summary>
    /// One PutBucketLifecycleConfiguration call stores both rules it carries on a directory bucket;
    /// a later single-rule put replaces the whole set, and deleting it leaves no configuration.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-lifecycle-put-stores-two-rules-in-one-call")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3c = ctx.S3Control;
        var (bucket, _) = await S3Fidelity.FirstZoneDirectoryBucket(ctx, "sim2real-lc2-");

        var sized = new LifecycleFilter { And = new LifecycleRuleAndOperator { Prefix = "logs/", ObjectSizeGreaterThan = 500, ObjectSizeLessThan = 64000 } };
        var uploads = new LifecycleFilter { Prefix = "uploads/" };
        var abort = new LifecycleRule
        {
            Id = "abort-stale-uploads",
            Status = LifecycleRuleStatus.Enabled,
            Filter = uploads,
            AbortIncompleteMultipartUpload = new LifecycleRuleAbortIncompleteMultipartUpload { DaysAfterInitiation = 3 },
        };
        await S3Fidelity.PutLifecycle(
            s3c,
            bucket,
            new LifecycleRule { Id = "expire-sized-logs", Status = LifecycleRuleStatus.Enabled, Filter = sized, Expiration = new LifecycleRuleExpiration { Days = 7 } },
            abort);
        ctx.OnCleanup(() => FidelityContext.CaptureError(() => s3c.DeleteLifecycleConfigurationAsync(bucket)));

        var both = await Summary(s3c, bucket);
        var ids = both.Keys.Order(StringComparer.Ordinal).ToList();
        Ensure(ids.SequenceEqual(["abort-stale-uploads", "expire-sized-logs"]), $"the stored rule ids are {Py.Repr(ids)}");
        var expireWant = new List<object?> { S3Fidelity.Boto(sized), S3Fidelity.Dict(("Days", 7)), null };
        Ensure(Py.Equal(both["expire-sized-logs"], expireWant), $"the expiration rule reads back as {Py.Repr(both["expire-sized-logs"])}");
        var abortWant = new List<object?> { S3Fidelity.Boto(uploads), null, S3Fidelity.Dict(("DaysAfterInitiation", 3)) };
        Ensure(Py.Equal(both["abort-stale-uploads"], abortWant), $"the multipart-abort rule reads back as {Py.Repr(both["abort-stale-uploads"])}");

        await S3Fidelity.PutLifecycle(s3c, bucket, abort);
        var one = await Summary(s3c, bucket);
        var oneIds = one.Keys.Order(StringComparer.Ordinal).ToList();
        Ensure(oneIds.SequenceEqual(["abort-stale-uploads"]), $"a one-rule put left the rule ids {Py.Repr(oneIds)}; it replaces the whole configuration");

        await s3c.DeleteLifecycleConfigurationAsync(bucket);
        var gone = await S3Fidelity.LifecycleRefusal(ctx, bucket);
        Ensure(
            gone == ("NoSuchLifecycleConfiguration", "The bucket lifecycle configuration does not exist"),
            $"reading the deleted configuration gave {S3Fidelity.Repr(gone)}");
    }

    /// <summary><c>_summary</c>: each rule's (Filter, Expiration, AbortIncompleteMultipartUpload), by ID.</summary>
    private static async Task<Dictionary<string, List<object?>>> Summary(IAmazonS3 s3, string bucket) =>
        (await S3Fidelity.StoredLifecycleRules(s3, bucket)).ToDictionary(
            r => (string)r["ID"]!,
            r => new List<object?> { r.GetValueOrDefault("Filter"), r.GetValueOrDefault("Expiration"), r.GetValueOrDefault("AbortIncompleteMultipartUpload") },
            StringComparer.Ordinal);
}
