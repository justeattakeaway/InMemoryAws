// Translated from behavioral/s3/check_s3_oc_derivation_groups_the_task_buckets_by_object_ownership.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-oc-derivation-groups-the-task-buckets-by-object-ownership</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3OcDerivationGroupsTheTaskBucketsByObjectOwnership
{
    /// <summary>
    /// Three configured buckets group as two BucketOwnerEnforced and one ObjectWriter. Versioning,
    /// lifecycle, metrics and intelligent-tiering config must not perturb the read.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-oc-derivation-groups-the-task-buckets-by-object-ownership")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var first = await S3Fidelity.NewBucket(ctx, "sim2real-oc-t1-", r => r.ObjectOwnership = ObjectOwnership.BucketOwnerEnforced);
        await s3.PutBucketIntelligentTieringConfigurationAsync(new PutBucketIntelligentTieringConfigurationRequest
        {
            BucketName = first,
            IntelligentTieringId = "tiering",
            IntelligentTieringConfiguration = new IntelligentTieringConfiguration
            {
                IntelligentTieringId = "tiering",
                Status = IntelligentTieringStatus.Enabled,
                IntelligentTieringFilter = S3Fidelity.TieringAndFilter("documents/", ("department", "finance")),
                Tierings =
                [
                    new Tiering { Days = 90, AccessTier = IntelligentTieringAccessTier.ARCHIVE_ACCESS },
                    new Tiering { Days = 180, AccessTier = IntelligentTieringAccessTier.DEEP_ARCHIVE_ACCESS },
                ],
            },
        });
        var second = await S3Fidelity.NewBucket(ctx, "sim2real-oc-t2-", r => r.ObjectOwnership = ObjectOwnership.BucketOwnerEnforced);
        await S3Fidelity.EnableVersioning(s3, second);
        await s3.PutBucketMetricsConfigurationAsync(new PutBucketMetricsConfigurationRequest
        {
            BucketName = second,
            MetricsId = "EntireBucketMetrics",
            MetricsConfiguration = new MetricsConfiguration { MetricsId = "EntireBucketMetrics" },
        });
        var third = await S3Fidelity.NewBucket(ctx, "sim2real-oc-t3-", r =>
        {
            r.ObjectOwnership = ObjectOwnership.ObjectWriter;
            r.CannedACL = S3CannedACL.Private;
        });
        await S3Fidelity.EnableVersioning(s3, third);
        await s3.PutLifecycleConfigurationAsync(new PutLifecycleConfigurationRequest
        {
            BucketName = third,
            Configuration = new LifecycleConfiguration
            {
                Rules =
                [
                    new LifecycleRule { Id = "expire", Status = LifecycleRuleStatus.Enabled, Filter = new LifecycleFilter(), Expiration = new LifecycleRuleExpiration { Days = 365 } },
                    new LifecycleRule { Id = "logs", Status = LifecycleRuleStatus.Enabled, Filter = new LifecycleFilter { Prefix = "logs/" }, Expiration = new LifecycleRuleExpiration { Days = 30 } },
                ],
            },
        });
        var grouping = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var bucket in new[] { first, second, third })
        {
            var rules = await S3Fidelity.OwnershipRules(s3, bucket);
            Ensure(rules.Count == 1, $"{Py.Repr(bucket)} must carry exactly one rule; got {Py.Repr(rules)}");
            var value = rules[0] ?? "None";
            if (!grouping.TryGetValue(value, out var members))
            {
                grouping[value] = members = [];
            }

            members.Add(bucket);
        }

        var want = new SortedDictionary<string, List<string>>(StringComparer.Ordinal)
        {
            ["BucketOwnerEnforced"] = [.. new[] { first, second }.Order(StringComparer.Ordinal)],
            ["ObjectWriter"] = [third],
        };
        var got = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var (k, v) in grouping)
        {
            got[k] = [.. v.Order(StringComparer.Ordinal)];
        }

        Ensure(
            got.Count == want.Count && got.All(p => want.TryGetValue(p.Key, out var w) && w.SequenceEqual(p.Value)),
            $"the derivation must group the buckets as {Py.Repr(want)}; got {Py.Repr(got)}");
        var grants = await S3Fidelity.LabelledBucketGrants(s3, third);
        Ensure(
            grants.SequenceEqual([("owner", "FULL_CONTROL")]),
            $"the ObjectWriter bucket created with ACL=private must carry the owner's FULL_CONTROL alone; got {Py.Repr(grants)}");
    }
}
