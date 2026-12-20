// Translated from behavioral/s3/check_lifecycle_configuration_put_on_a_missing_bucket_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.lifecycle-configuration-put-on-a-missing-bucket-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class LifecycleConfigurationPutOnAMissingBucketRejected
{
    private static readonly (string? Code, string? Message) Missing = ("NoSuchBucket", "The specified bucket does not exist");

    /// <summary>
    /// A lifecycle configuration sent to a bucket name that is not a bucket, never created or
    /// already deleted, is refused with NoSuchBucket and creates no bucket, while the same
    /// configuration is stored on a live bucket.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_PutBucketLifecycleConfiguration.html
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/ErrorResponses.html
    /// </summary>
    [Test]
    [DisplayName("s3.lifecycle-configuration-put-on-a-missing-bucket-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var live = FidelityContext.UniqueName("lcmiss-live-");
        var doomed = FidelityContext.UniqueName("lcmiss-gone-");
        var never = FidelityContext.UniqueName("lcmiss-none-");
        await s3.PutBucketAsync(S3Fidelity.CreateBucketRequest(ctx, live));
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, live));
        await PutLifecycle(s3, live, "archive-expiry", 30);

        var deadline = FidelityTime.StartNew();
        List<string?> stored;
        while (true)
        {
            stored = await RuleIds(s3, live);
            if (stored.SequenceEqual(["archive-expiry"]) || deadline.Elapsed.TotalSeconds > 60.0)
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1.0));
        }

        Ensure(stored.SequenceEqual(["archive-expiry"]), $"the live bucket should hold rule archive-expiry; read {Py.Repr(stored)}");
        var refused = await CodeAndMessage(() => PutLifecycle(s3, never, "archive-expiry", 30));
        Ensure(refused == Missing, $"a lifecycle put on a never-created bucket gave {S3Fidelity.Repr(refused)}, expected {S3Fidelity.Repr(Missing)}");
        Ensure(await HeadStatus(s3, never) == "404", "the refused lifecycle put left a bucket behind under its name");
        var readNone = await CodeAndMessage(() => s3.GetLifecycleConfigurationAsync(new GetLifecycleConfigurationRequest { BucketName = never }));
        Ensure(readNone == Missing, $"GetBucketLifecycleConfiguration on the never-created name gave {S3Fidelity.Repr(readNone)}");

        await s3.PutBucketAsync(S3Fidelity.CreateBucketRequest(ctx, doomed));
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, doomed));
        await s3.DeleteBucketAsync(doomed);
        deadline = FidelityTime.StartNew();
        string head;
        while (true)
        {
            head = await HeadStatus(s3, doomed);
            if (head == "404" || deadline.Elapsed.TotalSeconds > 120.0)
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2.0));
        }

        Ensure(head == "404", $"HeadBucket on the deleted bucket should answer 404; answered {Py.Repr(head)}");
        var afterDelete = await CodeAndMessage(() => PutLifecycle(s3, doomed, "late-rule", 7));
        Ensure(afterDelete == Missing, $"a lifecycle put on the deleted bucket gave {S3Fidelity.Repr(afterDelete)}, expected {S3Fidelity.Repr(Missing)}");
        Ensure(await HeadStatus(s3, doomed) == "404", "the deleted bucket answers HeadBucket again after the refused put");
        var kept = await RuleIds(s3, live);
        Ensure(kept.SequenceEqual(["archive-expiry"]), $"the live bucket's rules changed to {Py.Repr(kept)} after the refusals");
    }

    /// <summary><c>_lifecycle(rule_id, days)</c>, put on <paramref name="bucket"/>.</summary>
    private static Task<PutLifecycleConfigurationResponse> PutLifecycle(IAmazonS3 s3, string bucket, string ruleId, int days) =>
        s3.PutLifecycleConfigurationAsync(new PutLifecycleConfigurationRequest
        {
            BucketName = bucket,
            Configuration = new LifecycleConfiguration
            {
                Rules =
                [
                    new LifecycleRule
                    {
                        Id = ruleId,
                        Filter = new LifecycleFilter { Prefix = "archive/" },
                        Status = LifecycleRuleStatus.Enabled,
                        Expiration = new LifecycleRuleExpiration { Days = days },
                    },
                ],
            },
        });

    private static Task<(string? Code, string? Message)> CodeAndMessage(Func<Task> call) =>
        S3Fidelity.ErrorPair(call, "the call was expected to be refused but succeeded");

    /// <summary><c>_head_status</c>: "200", or the HTTP status HeadBucket was refused with.</summary>
    private static async Task<string> HeadStatus(IAmazonS3 s3, string bucket)
    {
        var error = await FidelityContext.CaptureError(() => s3.HeadBucketAsync(new HeadBucketRequest { BucketName = bucket }));
        return error is null ? "200" : ((int)error.StatusCode).ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary><c>_rule_ids</c>, with the NoSuchLifecycleConfiguration the loop tolerates read as no rules.</summary>
    private static async Task<List<string?>> RuleIds(IAmazonS3 s3, string bucket)
    {
        var (rules, code) = await S3Fidelity.LifecycleRules(s3, bucket);
        if (rules is null)
        {
            Ensure(code == "NoSuchLifecycleConfiguration", $"GetBucketLifecycleConfiguration raised {code}");
            return [];
        }

        return [.. rules.Select(r => r.GetValueOrDefault("ID") as string)];
    }
}
