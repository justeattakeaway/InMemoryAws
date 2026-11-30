// Translated from behavioral/s3/check_directory_bucket_lifecycle_transition_action_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-lifecycle-transition-action-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketLifecycleTransitionActionRejected
{
    private const string Check = "directory-bucket-lifecycle-transition-action-rejected";

    /// <summary>
    /// A directory bucket takes a lifecycle expiration rule but refuses a rule with a transition
    /// action, keeping its prior configuration; a general-purpose bucket accepts the same rule.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-lifecycle-transition-action-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucketOps = ctx.S3Control;
        var directory = await S3Fidelity.DirectoryBucket(ctx, bucketOps, "sim2real-dblc-");
        var general = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-dblc-gp-");

        var expireRule = new LifecycleRule
        {
            Id = "expire-scratch",
            Status = LifecycleRuleStatus.Enabled,
            Filter = new LifecycleFilter { Prefix = "scratch/" },
            Expiration = new LifecycleRuleExpiration { Days = 3 },
            AbortIncompleteMultipartUpload = new LifecycleRuleAbortIncompleteMultipartUpload { DaysAfterInitiation = 1 },
        };
        var transitionRule = S3Fidelity.TransitionRule("archive-reports", "reports/", [(30, "STANDARD_IA")]);

        // Positive control: expiration and multipart abort are lifecycle actions a directory bucket has.
        await S3Fidelity.PutLifecycle(bucketOps, directory, expireRule);
        AssertOnlyExpireRule(await Rules(bucketOps, directory), expireRule, "after the expiration rule was put");

        // Break one thing: add a rule whose only action is a storage-class transition.
        var got = await S3Fidelity.ErrorPair(
            () => S3Fidelity.PutLifecycle(bucketOps, directory, expireRule, transitionRule),
            "the call was expected to be refused but returned a success");
        Ensure(
            got == ("NotImplemented", "Transition rules are not supported in S3 Express lifecycle configurations."),
            $"a transition rule on a directory bucket answered {S3Fidelity.Repr(got)}");

        // Effect absent: the configuration is still the one the positive control wrote.
        AssertOnlyExpireRule(await Rules(bucketOps, directory), expireRule, "after the transition rule was refused");

        // Legal neighbour: the identical two-rule configuration on a general-purpose bucket.
        await S3Fidelity.PutLifecycle(s3, general, expireRule, transitionRule);
        var rules = await Rules(s3, general);
        var ids = rules.Keys.Order(StringComparer.Ordinal).ToList();
        Ensure(ids.SequenceEqual(["archive-reports", "expire-scratch"]), $"the general-purpose bucket's rules read back as {Py.Repr(ids)}");
        var transitions = rules["archive-reports"].GetValueOrDefault("Transitions");
        Ensure(
            Py.Equal(transitions, new List<object?> { S3Fidelity.Dict(("Days", 30), ("StorageClass", "STANDARD_IA")) }),
            $"the general-purpose bucket's transition read back as {Py.Repr(transitions)}");
    }

    /// <summary><c>_rules</c>: the bucket's lifecycle rules as read back, keyed by rule ID.</summary>
    private static async Task<Dictionary<string, Dictionary<string, object?>>> Rules(IAmazonS3 s3, string bucket) =>
        (await S3Fidelity.StoredLifecycleRules(s3, bucket)).ToDictionary(r => (string)r["ID"]!, StringComparer.Ordinal);

    private static void AssertOnlyExpireRule(Dictionary<string, Dictionary<string, object?>> rules, LifecycleRule expireRule, string when)
    {
        var ids = rules.Keys.Order(StringComparer.Ordinal).ToList();
        Ensure(ids.SequenceEqual(["expire-scratch"]), $"{when}, the directory bucket's rule IDs read back as {Py.Repr(ids)}");
        var rule = rules["expire-scratch"];
        Ensure(!rule.ContainsKey("Transitions"), $"{when}, the directory bucket's rule carries Transitions {Py.Repr(rule.GetValueOrDefault("Transitions"))}");
        Ensure(Py.Equal(rule, S3Fidelity.Boto(expireRule)), $"{when}, the directory bucket's rule read back as {Py.Repr(rule)}");
    }
}
