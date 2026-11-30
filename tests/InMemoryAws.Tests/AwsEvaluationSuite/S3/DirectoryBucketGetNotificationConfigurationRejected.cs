// Translated from behavioral/s3/check_directory_bucket_get_notification_configuration_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-get-notification-configuration-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketGetNotificationConfigurationRejected
{
    /// <summary>Zone ids that host S3 Express One Zone, per Region; the first one that accepts the bucket is used.</summary>
    private static readonly Dictionary<string, string[]> ExpressZones = new(StringComparer.Ordinal)
    {
        ["us-west-2"] = ["usw2-az1", "usw2-az3", "usw2-az4"],
        ["us-east-1"] = ["use1-az4", "use1-az5", "use1-az6"],
        ["us-east-2"] = ["use2-az1", "use2-az2"],
        ["eu-west-1"] = ["euw1-az1", "euw1-az3"],
        ["ap-northeast-1"] = ["apne1-az1", "apne1-az4"],
    };

    /// <summary>
    /// GetBucketNotificationConfiguration is refused on a directory bucket that exists, while the
    /// same read on a general purpose bucket answers an empty configuration.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-get-notification-configuration-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3Control;

        var general = await S3Fidelity.CreateBucket(ctx, "sim2real-gpnc-", s3);
        var control = await s3.GetBucketNotificationAsync(general);
        var configured = new List<string>();
        if (control.TopicConfigurations is { Count: > 0 })
        {
            configured.Add("TopicConfigurations");
        }

        if (control.QueueConfigurations is { Count: > 0 })
        {
            configured.Add("QueueConfigurations");
        }

        if (control.LambdaFunctionConfigurations is { Count: > 0 })
        {
            configured.Add("LambdaFunctionConfigurations");
        }

        if (control.EventBridgeConfiguration is not null)
        {
            configured.Add("EventBridgeConfiguration");
        }

        Ensure(configured.Count == 0, $"a new general purpose bucket read back notifications {Py.Repr(configured)}");

        Ensure(ExpressZones.TryGetValue(ctx.Region, out var zones), $"no S3 Express zone ids listed for Region {Py.Repr(ctx.Region)}");
        var (directory, _) = await S3Fidelity.CreateDirectoryBucket(ctx, s3, FidelityContext.UniqueName("sim2real-dbnc-"), zones);
        var present = (int)(await s3.HeadBucketAsync(new HeadBucketRequest { BucketName = directory })).HttpStatusCode;
        Ensure(present == 200, $"HeadBucket on the new directory bucket answered {present}");

        var (code, status, message) = await S3Fidelity.ErrorWithStatus(
            () => s3.GetBucketNotificationAsync(directory),
            "the call was expected to be refused but succeeded");
        Ensure(
            (code, message) == ("MethodNotAllowed", "The specified method is not allowed against this resource."),
            $"GetBucketNotificationConfiguration on a directory bucket answered ({Py.Repr(code)}, {Py.Repr(message)})");
        Ensure(status == 405, $"the refused read answered HTTP {status}, expected 405");

        var again = (int)(await s3.HeadBucketAsync(new HeadBucketRequest { BucketName = directory })).HttpStatusCode;
        Ensure(again == 200, $"after the refused read HeadBucket answered {again}, expected 200");
    }
}
