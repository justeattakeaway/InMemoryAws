// Translated from behavioral/s3/check_directory_bucket_lifecycle_transition_minimum_size_header_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-lifecycle-transition-minimum-size-header-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketLifecycleTransitionMinimumSizeHeaderRejected
{
    /// <summary>The Availability Zone ID a directory bucket is placed in, per Region that serves them.</summary>
    private static readonly Dictionary<string, string> ZoneByRegion = new(StringComparer.Ordinal)
    {
        ["us-east-1"] = "use1-az4",
        ["us-east-2"] = "use2-az1",
        ["us-west-2"] = "usw2-az1",
        ["eu-west-1"] = "euw1-az1",
        ["eu-central-1"] = "euc1-az1",
        ["ap-northeast-1"] = "apne1-az4",
    };

    /// <summary>
    /// A directory bucket refuses a lifecycle PUT that names a transition default minimum object
    /// size and stores nothing, while the same rules without that header are stored and read back.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-lifecycle-transition-minimum-size-header-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3Control;
        var bucket = await S3Fidelity.ZonalDirectoryBucket(ctx, "sim2real-dblc-", ZoneByRegion);

        var (code, message) = await S3Fidelity.ErrorPair(
            () => s3.PutLifecycleConfigurationAsync(new PutLifecycleConfigurationRequest
            {
                BucketName = bucket,
                Configuration = new LifecycleConfiguration { Rules = [Rule()] },
                TransitionDefaultMinimumObjectSize = new TransitionDefaultMinimumObjectSize("varies_by_storage_class"),
            }),
            "the request was accepted");
        Ensure(code == "NotImplemented", $"the PUT with the size header answered code {Py.Repr(code)}");
        Ensure(
            message == "A header you provided implies functionality that is not implemented",
            $"the PUT with the size header answered message {Py.Repr(message)}");

        var (absentCode, absentMessage) = await S3Fidelity.LifecycleRefusal(ctx, bucket);
        Ensure(absentCode == "NoSuchLifecycleConfiguration", $"after the refused PUT the read answered code {Py.Repr(absentCode)}");
        Ensure(
            absentMessage == "The bucket lifecycle configuration does not exist",
            $"after the refused PUT the read answered message {Py.Repr(absentMessage)}");

        await S3Fidelity.PutLifecycle(s3, bucket, Rule());
        var stored = await s3.GetLifecycleConfigurationAsync(new GetLifecycleConfigurationRequest { BucketName = bucket });
        var rules = (stored.Configuration?.Rules ?? []).Select(S3Fidelity.Boto)
            .Select(r => (object?)new List<object?> { r["ID"], r["Status"], r.GetValueOrDefault("Filter"), r.GetValueOrDefault("Expiration") })
            .ToList();
        var want = new List<object?>
        {
            new List<object?> { "expire-scratch", "Enabled", S3Fidelity.Dict(("Prefix", "scratch/")), S3Fidelity.Dict(("Days", 3)) },
        };
        Ensure(Py.Equal(rules, want), $"the accepted PUT read back as {Py.Repr(rules)}");
        Ensure(
            stored.TransitionDefaultMinimumObjectSize is null,
            $"a directory bucket's lifecycle read carried {Py.Repr(stored.TransitionDefaultMinimumObjectSize?.Value)}");
    }

    private static LifecycleRule Rule() => new()
    {
        Id = "expire-scratch",
        Filter = new LifecycleFilter { Prefix = "scratch/" },
        Status = LifecycleRuleStatus.Enabled,
        Expiration = new LifecycleRuleExpiration { Days = 3 },
    };
}
