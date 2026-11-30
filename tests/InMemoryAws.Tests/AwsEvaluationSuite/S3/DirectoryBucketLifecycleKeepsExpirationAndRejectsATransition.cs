// Translated from behavioral/s3/check_directory_bucket_lifecycle_keeps_expiration_and_rejects_a_transition.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-lifecycle-keeps-expiration-and-rejects-a-transition</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketLifecycleKeepsExpirationAndRejectsATransition
{
    /// <summary>Availability Zone ids are the same in every account; a directory bucket's name carries one.</summary>
    private static readonly Dictionary<string, string> ZoneByRegion = new(StringComparer.Ordinal)
    {
        ["us-west-2"] = "usw2-az1",
        ["us-east-1"] = "use1-az4",
    };

    /// <summary>
    /// A directory bucket stores an expiration lifecycle rule but refuses a storage-class
    /// transition, leaving the stored rule as it was; deleting the configuration removes it.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-lifecycle-keeps-expiration-and-rejects-a-transition")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var control = ctx.S3Control;
        var bucket = await S3Fidelity.ZonalDirectoryBucket(ctx, "sim2real-dirlc-", ZoneByRegion);

        var expire = new LifecycleRule
        {
            Id = "expire-scratch",
            Filter = new LifecycleFilter { Prefix = "scratch/" },
            Status = LifecycleRuleStatus.Enabled,
            Expiration = new LifecycleRuleExpiration { Days = 7 },
            AbortIncompleteMultipartUpload = new LifecycleRuleAbortIncompleteMultipartUpload { DaysAfterInitiation = 3 },
        };
        var transition = S3Fidelity.TransitionRule("tier-scratch", "scratch/", [(30, "STANDARD_IA")]);

        await S3Fidelity.PutLifecycle(control, bucket, expire);
        ctx.OnCleanup(() => FidelityContext.CaptureError(() => control.DeleteLifecycleConfigurationAsync(bucket)));
        var stored = await S3Fidelity.StoredLifecycleRules(control, bucket);
        Ensure(Py.Equal(stored.Select(View).ToList(), new List<object?> { View(S3Fidelity.Boto(expire)) }), $"the expiration rule read back as {Py.Repr(stored)}");

        var got = await S3Fidelity.ErrorPair(() => S3Fidelity.PutLifecycle(control, bucket, transition), "the call was expected to be refused but succeeded");
        Ensure(
            got == ("NotImplemented", "Transition rules are not supported in S3 Express lifecycle configurations."),
            $"a transition rule on a directory bucket was answered {S3Fidelity.Repr(got)}");

        var kept = await S3Fidelity.StoredLifecycleRules(control, bucket);
        Ensure(Py.Equal(kept.Select(View).ToList(), new List<object?> { View(S3Fidelity.Boto(expire)) }), $"the refused transition changed the stored rules to {Py.Repr(kept)}");

        await control.DeleteLifecycleConfigurationAsync(bucket);
        var gone = await S3Fidelity.LifecycleRefusal(ctx, bucket);
        Ensure(
            gone == ("NoSuchLifecycleConfiguration", "The bucket lifecycle configuration does not exist"),
            $"reading the deleted lifecycle configuration was answered {S3Fidelity.Repr(gone)}");
    }

    /// <summary><c>_rule_view</c>: the fields a rule was written with, as the read returns them.</summary>
    private static Dictionary<string, object?> View(Dictionary<string, object?> rule) =>
        new[] { "ID", "Filter", "Status", "Expiration", "AbortIncompleteMultipartUpload", "Transitions" }
            .ToDictionary(k => k, k => rule.GetValueOrDefault(k), StringComparer.Ordinal);
}
