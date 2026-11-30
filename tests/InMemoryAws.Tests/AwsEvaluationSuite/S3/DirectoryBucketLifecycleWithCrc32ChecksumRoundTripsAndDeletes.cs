// Translated from behavioral/s3/check_directory_bucket_lifecycle_with_crc32_checksum_round_trips_and_deletes.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-lifecycle-with-crc32-checksum-round-trips-and-deletes</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketLifecycleWithCrc32ChecksumRoundTripsAndDeletes
{
    /// <summary>Availability Zone IDs (not names) that host S3 Express One Zone; IDs are the same in every account.</summary>
    private static readonly Dictionary<string, string> ExpressZone = new(StringComparer.Ordinal)
    {
        ["us-east-1"] = "use1-az4",
        ["us-east-2"] = "use2-az1",
        ["us-west-2"] = "usw2-az3",
        ["eu-west-1"] = "euw1-az1",
        ["ap-northeast-1"] = "apne1-az4",
    };

    /// <summary>
    /// A directory bucket stores an expiration lifecycle sent with a CRC32 request checksum and
    /// returns it rule for rule; once deleted, the read is refused NoSuchLifecycleConfiguration.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-lifecycle-with-crc32-checksum-round-trips-and-deletes")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3Control;
        var bucket = await S3Fidelity.ZonalDirectoryBucket(ctx, "sim2real-dblc-", ExpressZone);

        LifecycleRule[] rules =
        [
            new()
            {
                Id = "expire-staging",
                Status = LifecycleRuleStatus.Enabled,
                Filter = new LifecycleFilter { Prefix = "staging/" },
                Expiration = new LifecycleRuleExpiration { Days = 3 },
            },
            new()
            {
                Id = "abort-stalled-uploads",
                Status = LifecycleRuleStatus.Enabled,
                Filter = new LifecycleFilter { Prefix = string.Empty },
                AbortIncompleteMultipartUpload = new LifecycleRuleAbortIncompleteMultipartUpload { DaysAfterInitiation = 1 },
            },
        ];
        await s3.PutLifecycleConfigurationAsync(new PutLifecycleConfigurationRequest
        {
            BucketName = bucket,
            ChecksumAlgorithm = ChecksumAlgorithm.CRC32,
            Configuration = new LifecycleConfiguration { Rules = [.. rules] },
        });
        ctx.OnCleanup(() => FidelityContext.CaptureError(() => s3.DeleteLifecycleConfigurationAsync(bucket)));

        var stored = await S3Fidelity.StoredLifecycleRules(s3, bucket);
        var sent = S3Fidelity.BotoRules(rules).OrderBy(r => (string)r["ID"]!, StringComparer.Ordinal).ToList();
        var gotRules = stored.OrderBy(r => (string?)r.GetValueOrDefault("ID") ?? string.Empty, StringComparer.Ordinal).ToList();
        Ensure(Py.Equal(gotRules, sent), $"the directory bucket stored {Py.Repr(gotRules)}, expected {Py.Repr(sent)}");

        await s3.DeleteLifecycleConfigurationAsync(bucket);
        var got = await S3Fidelity.LifecycleRefusal(ctx, bucket);
        (string?, string?) gone = ("NoSuchLifecycleConfiguration", "The bucket lifecycle configuration does not exist");
        Ensure(got == gone, $"reading the deleted lifecycle answered {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(gone)}");
    }
}
