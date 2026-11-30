// Translated from behavioral/s3/check_mbes_reset_converges_to_the_same_keys_with_fresh_version_ids.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3MbesEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.mbes-reset-converges-to-the-same-keys-with-fresh-version-ids</summary>
[Category("AwsEvaluationSuite")]
public sealed class MbesResetConvergesToTheSameKeysWithFreshVersionIds
{
    /// <summary>
    /// Per-bucket reset (purge every version, re-put the seed) converges, re-minting ids that stay
    /// fresh across rounds AND across sibling service buckets seeded with byte-identical content.
    /// </summary>
    [Test]
    [DisplayName("s3.mbes-reset-converges-to-the-same-keys-with-fresh-version-ids")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var label in new[] { "eks", "sagemaker" })
        {
            var bucket = await Bucket(ctx, label);
            var service = Service(bucket);
            var seed = new Dictionary<string, byte[]> { [$"{service}-file1.txt"] = File1, [$"{service}-file2.txt"] = File2 };

            var rounds = new List<List<(string Kind, string Key, string VersionId, bool IsLatest)>>();
            for (var round = 0; round < 2; round++)
            {
                await Purge(s3, bucket);
                foreach (var (key, body) in seed)
                {
                    await Put(s3, bucket, key, body);
                }

                rounds.Add(await Entries(s3, bucket));
            }

            for (var i = 1; i <= rounds.Count; i++)
            {
                var entries = rounds[i - 1];
                Ensure(entries.Count == 2, $"{label} reset round {i} must leave exactly two entries; got {Repr(entries)}");
                Ensure(
                    entries.Select(e => e.Key).Order(StringComparer.Ordinal).SequenceEqual(seed.Keys.Order(StringComparer.Ordinal)),
                    $"{label} reset round {i} must converge on the seed keys; got {Repr(entries)}");
                Ensure(
                    entries.All(e => e.Kind == "version" && e.IsLatest),
                    $"{label} reset round {i} must leave one latest version per key and no markers; got {Repr(entries)}");
            }

            var first = rounds[0].Select(e => e.VersionId).ToHashSet(StringComparer.Ordinal);
            var second = rounds[1].Select(e => e.VersionId).ToHashSet(StringComparer.Ordinal);
            var shared = first.Intersect(second, StringComparer.Ordinal).ToHashSet(StringComparer.Ordinal);
            Ensure(shared.Count == 0, $"{label}: S3 never reuses a version id, so the second reset's ids must all be new; shared {Py.Repr(shared)}");
            var collided = first.Union(second, StringComparer.Ordinal).Intersect(seenIds, StringComparer.Ordinal).ToHashSet(StringComparer.Ordinal);
            Ensure(
                collided.Count == 0,
                $"{label}'s version ids must not collide with an earlier bucket's, even though both were seeded with byte-identical content; shared {Py.Repr(collided)}");
            seenIds.UnionWith(first);
            seenIds.UnionWith(second);
        }
    }
}
