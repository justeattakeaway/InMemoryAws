// Translated from behavioral/s3/check_directory_bucket_lifecycle_date_and_delete_marker_expiry_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-lifecycle-date-and-delete-marker-expiry-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketLifecycleDateAndDeleteMarkerExpiryRejected
{
    private const string Check = "directory-bucket-lifecycle-date-and-delete-marker-expiry-rejected";

    /// <summary>
    /// A directory bucket's lifecycle expires objects by Days only: an Expiration by Date or by
    /// ExpiredObjectDeleteMarker is refused and leaves the Days rule stored, while a general purpose
    /// bucket stores both of those rules.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-lifecycle-date-and-delete-marker-expiry-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3Control;

        var midnight = DateTime.SpecifyKind(FidelityTime.UtcNow.UtcDateTime.Date.AddDays(60), DateTimeKind.Utc);
        var byDate = Rule("by-date", new LifecycleRuleExpiration { Date = midnight });
        var byMarker = Rule("by-marker", new LifecycleRuleExpiration { ExpiredObjectDeleteMarker = true });

        // A general purpose bucket stores the same two expirations the directory bucket refuses.
        var general = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-dblc-gp-");
        await S3Fidelity.PutLifecycle(s3, general, byDate);
        await Converge(ctx, s3, general, byDate);
        await S3Fidelity.PutLifecycle(s3, general, byMarker);
        await Converge(ctx, s3, general, byMarker);

        var (bucket, _) = await S3Fidelity.FirstZoneDirectoryBucket(ctx, "sim2real-dblc-");
        var byDays = Rule("by-days", new LifecycleRuleExpiration { Days = 7 });
        await S3Fidelity.PutLifecycle(s3, bucket, byDays);
        await Converge(ctx, s3, bucket, byDays);

        var got = await S3Fidelity.ErrorPair(() => S3Fidelity.PutLifecycle(s3, bucket, byDate), "the lifecycle put should be refused, it returned a success");
        Ensure(
            got == ("NotImplemented", "Expiration based on Date is not supported in S3 Express lifecycle configurations."),
            $"an Expiration by Date on a directory bucket gave {S3Fidelity.Repr(got)}");
        await Converge(ctx, s3, bucket, byDays);

        got = await S3Fidelity.ErrorPair(() => S3Fidelity.PutLifecycle(s3, bucket, byMarker), "the lifecycle put should be refused, it returned a success");
        Ensure(
            got == ("NotImplemented", "Noncurrent version and delete marker expiration rules are not supported in S3 Express lifecycle configurations."),
            $"an Expiration by ExpiredObjectDeleteMarker on a directory bucket gave {S3Fidelity.Repr(got)}");
        await Converge(ctx, s3, bucket, byDays);
    }

    private static LifecycleRule Rule(string id, LifecycleRuleExpiration expiration) => new()
    {
        Id = id,
        Status = LifecycleRuleStatus.Enabled,
        Filter = new LifecycleFilter { Prefix = "tmp/" },
        Expiration = expiration,
    };

    /// <summary><c>_converge</c>: re-reads the bucket's rules until they equal <c>[want]</c>.</summary>
    private static async Task Converge(FidelityContext ctx, IAmazonS3 s3, string bucket, LifecycleRule want)
    {
        var expected = S3Fidelity.BotoRules(want);
        var budget = Math.Max(15.0, Math.Min(90.0, ctx.TimeLeftSeconds - 30));
        var have = await S3Fidelity.PollLifecycleRules(s3, bucket, seen => Py.Equal(seen, expected), budget);
        Ensure(Py.Equal(have, expected), $"bucket {bucket} lifecycle read {Py.Repr(have)}, expected {Py.Repr(expected)}");
    }
}
