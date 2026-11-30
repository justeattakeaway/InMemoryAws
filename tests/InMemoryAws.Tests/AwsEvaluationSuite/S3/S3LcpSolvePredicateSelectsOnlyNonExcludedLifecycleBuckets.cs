// Translated from behavioral/s3/check_s3_lcp_solve_predicate_selects_only_non_excluded_lifecycle_buckets.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lcp-solve-predicate-selects-only-non-excluded-lifecycle-buckets</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3LcpSolvePredicateSelectsOnlyNonExcludedLifecycleBuckets
{
    /// <summary>
    /// Of six buckets, the name filter plus one GetBucketLifecycleConfiguration per survivor selects
    /// exactly the two non-excluded buckets with a configuration (live and disabled-only), never the
    /// plain, deleted-policy, or CloudTrail/CDK-named ones.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lcp-solve-predicate-selects-only-non-excluded-lifecycle-buckets")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bas = FidelityContext.UniqueName("sim2real-lcp-dv-");
        var rule = S3LcpFidelity.Expiring("expire-30", null, 30);
        var paused = S3LcpFidelity.Expiring("paused", null, 30, "Disabled");
        (string Role, LifecycleRule? Rules)[] roles =
        [
            ("ledger", rule), ("plain", null), ("retired", rule), ("paused", paused), ("cloudtrail-logs", rule), ("cdk-assets", rule),
        ];
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (role, rules) in roles)
        {
            var name = $"{bas}-{role}";
            var request = new PutBucketRequest { BucketName = name, UseClientRegion = false };
            // us-east-1 only because CreateBucket refuses a LocationConstraint there; region is ctx.region.
            if (ctx.Region != "us-east-1")
            {
                request.PutBucketConfiguration = new PutBucketConfiguration { LocationConstraint = new BucketLocationConstraint(ctx.Region) };
            }

            await s3.PutBucketAsync(request);
            ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, name));
            names[role] = name;
            if (rules is not null)
            {
                await S3Fidelity.PutLifecycle(s3, name, rules);
            }
        }

        await s3.DeleteLifecycleConfigurationAsync(new DeleteLifecycleConfigurationRequest { BucketName = names["retired"] });

        // Barrier: every bucket's lifecycle state settles before the predicate reads it once.
        (string Role, string[] Ids)[] wantState =
        [
            ("ledger", ["expire-30"]), ("plain", []), ("retired", []), ("paused", ["paused"]), ("cloudtrail-logs", ["expire-30"]), ("cdk-assets", ["expire-30"]),
        ];
        foreach (var (role, ids) in wantState)
        {
            Func<object?, bool> expect = ids.Length > 0
                ? r => S3LcpFidelity.RuleIds(r).SequenceEqual(ids)
                : r => Equals(r, "NoSuchLifecycleConfiguration");
            await S3LcpFidelity.SettledLifecycle(s3, names[role], expect, $"the {role} bucket's lifecycle state");
        }

        var candidates = await S3CoreFidelity.ListBucketNames(s3, bas);
        List<string> all = [.. names.Values.Order(StringComparer.Ordinal)];
        Ensure(
            candidates.Order(StringComparer.Ordinal).SequenceEqual(all),
            $"ListBuckets(Prefix={Py.Repr(bas)}) returned {Py.Repr(candidates.Order(StringComparer.Ordinal).ToList())}, expected {Py.Repr(all)}");
        List<string> survivors = [.. candidates.Where(n => !Excluded(n))];
        List<string> kept = [.. new[] { "ledger", "plain", "retired", "paused" }.Select(r => names[r]).Order(StringComparer.Ordinal)];
        Ensure(survivors.Order(StringComparer.Ordinal).SequenceEqual(kept), $"the name filter kept {Py.Repr(survivors.Order(StringComparer.Ordinal).ToList())}");

        var matches = new List<string>();
        foreach (var name in survivors)
        {
            if (S3LcpFidelity.IsConfig(await S3LcpFidelity.Lifecycle(s3, name)))
            {
                matches.Add(name);
            }
        }

        matches.Sort(StringComparer.Ordinal);
        List<string> expected = [.. new[] { names["ledger"], names["paused"] }.Order(StringComparer.Ordinal)];
        Ensure(
            matches.SequenceEqual(expected),
            $"the derivation selected {Py.Repr(matches)}, expected {Py.Repr(expected)} (the live policy and the "
            + "disabled-only one; never the plain or the deleted-policy bucket)");
    }

    /// <summary><c>_excluded(name)</c>: CDK asset, CloudTrail, deployments, do-not-delete.</summary>
    private static bool Excluded(string name) =>
        name.Contains("cdk-", StringComparison.Ordinal) || name.Contains("cloudtrail", StringComparison.Ordinal)
        || name.StartsWith("deployments", StringComparison.Ordinal) || name.StartsWith("do-not-delete-", StringComparison.Ordinal);
}
