// Translated from behavioral/s3/check_directory_bucket_lifecycle_transition_rule_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-lifecycle-transition-rule-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketLifecycleTransitionRuleRejected
{
    private const string Check = "directory-bucket-lifecycle-transition-rule-rejected";

    private const string TransitionMessage = "Transition rules are not supported in S3 Express lifecycle configurations.";

    /// <summary>Region-pinned: Availability Zone IDs the S3 User Guide lists as hosting directory buckets.</summary>
    private static readonly Dictionary<string, string> ZoneForRegion = new(StringComparer.Ordinal)
    {
        ["us-east-1"] = "use1-az6",
        ["us-east-2"] = "use2-az1",
        ["us-west-2"] = "usw2-az4",
        ["eu-west-1"] = "euw1-az3",
        ["ap-northeast-1"] = "apne1-az1",
    };

    /// <summary>
    /// A directory bucket stores an Expiration lifecycle rule but refuses a Transition rule, since
    /// its objects can only expire, and the refused write leaves the stored rules unchanged.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-lifecycle-transition-rule-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        if (!ZoneForRegion.TryGetValue(ctx.Region, out var zone))
        {
            throw Fail($"no directory-bucket Availability Zone ID is listed for region {Py.Repr(ctx.Region)}");
        }

        var control = ctx.S3Control;
        var bucket = $"{FidelityContext.UniqueName("sim2real-dlc-")}--{zone}--x-s3";
        await S3Fidelity.CreateDirectoryBucketRaw(control, bucket, S3Fidelity.DirectoryConfiguration(zone, tags: [new Tag { Key = "sim2real", Value = Check }]));
        ctx.OnCleanup(S3Fidelity.DeleteBucketTeardown(control, bucket));

        var expire = new LifecycleRule
        {
            Id = "expire-scratch",
            Status = LifecycleRuleStatus.Enabled,
            Filter = new LifecycleFilter { Prefix = "scratch/" },
            Expiration = new LifecycleRuleExpiration { Days = 3 },
        };
        var transition = S3Fidelity.TransitionRule("archive-scratch", "scratch/", [(30, "STANDARD_IA")]);

        await S3Fidelity.PutLifecycle(control, bucket, expire);
        var stored = await StoredRuleIds(ctx, control, bucket, ["expire-scratch"]);
        Ensure(Py.Equal(stored[0].GetValueOrDefault("Expiration"), S3Fidelity.Dict(("Days", 3))), $"the stored Expiration rule reads back as {Py.Repr(stored[0])}");

        var got = await S3Fidelity.ErrorPair(() => S3Fidelity.PutLifecycle(control, bucket, transition), "S3 accepted a lifecycle rule it should refuse");
        (string?, string?) expected = ("NotImplemented", TransitionMessage);
        Ensure(got == expected, $"a Transition rule on a directory bucket: expected {S3Fidelity.Repr(expected)}, got {S3Fidelity.Repr(got)}");

        var after = await StoredRuleIds(ctx, control, bucket, ["expire-scratch"]);
        Ensure(Py.Equal(after, stored), $"the refused write changed the stored rules to {Py.Repr(after)}");
    }

    /// <summary><c>_stored_rule_ids</c>: polls until three reads in a row list exactly <paramref name="want"/>.</summary>
    private static async Task<List<Dictionary<string, object?>>> StoredRuleIds(FidelityContext ctx, IAmazonS3 control, string bucket, string[] want)
    {
        var budget = Math.Max(10.0, Math.Min(90.0, ctx.TimeLeftSeconds - 30.0));
        var clock = FidelityTime.StartNew();
        var streak = 0;
        object? last = null;
        while (true)
        {
            var (rules, code) = await S3Fidelity.LifecycleRules(control, bucket);
            if (rules is not null)
            {
                last = rules;
                streak = rules.Select(r => (string?)r["ID"]).SequenceEqual(want) ? streak + 1 : 0;
            }
            else
            {
                (last, streak) = (code, 0);
            }

            if (streak >= 3)
            {
                return rules!;
            }

            if (clock.Elapsed.TotalSeconds > budget)
            {
                throw Fail($"lifecycle rules never settled on {Py.Repr(want)}; last read {Py.Repr(last)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }
}
