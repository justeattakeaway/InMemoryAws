// Translated from behavioral/s3/check_seeded_prefix_survives_clear_and_reseed_identically.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.seeded-prefix-survives-clear-and-reseed-identically</summary>
[Category("AwsEvaluationSuite")]
public sealed class SeededPrefixSurvivesClearAndReseedIdentically
{
    /// <summary>The exact content matters: the aggregate assertions below depend on the row count.</summary>
    private static readonly Dictionary<string, string> Seeded = new()
    {
        ["part-00000.csv"] = "deal_id,merchant_id,customerbaid,status\n1,m1,c1,ACTIVE\n2,m1,c2,ARCHIVED\n",
        ["part-00001.csv"] = "deal_id,merchant_id,customerbaid,status\n3,m2,c1,ACTIVE\n",
        ["part-00002.csv"] = "deal_id,merchant_id,customerbaid,status\n4,m3,c3,ACTIVE\n5,m3,c3,ACTIVE\n",
    };

    private const string Prefix = "deals/";

    private static readonly Dictionary<string, string> Tags = new() { ["Environment"] = "production", ["ReportType"] = "analysis" };

    /// <summary>
    /// Seeding a prefix is idempotent: a bulk delete that clears it, followed by re-seeding, must
    /// reproduce the identical key set, server-computed ETags, object tags and derived row aggregate:
    /// the invariant every later read of the prefix depends on.
    /// </summary>
    [Test]
    [DisplayName("s3.seeded-prefix-survives-clear-and-reseed-identically")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = FidelityContext.UniqueName("sim2real-scn-seed-");
        await s3.PutBucketAsync(S3Fidelity.CreateBucketRequest(ctx, bucket));
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = bucket, TagSet = [.. Tags.Select(t => new Tag { Key = t.Key, Value = t.Value })] });
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, bucket));

        var first = await Seed(s3, bucket);
        Ensure(first.Keys.Count == Seeded.Count, $"the first seeding produced {Py.Repr(Sorted(first.Keys))}; expected {Seeded.Count} objects");
        Ensure(
            first.TotalRows == 5,
            $"the seeded fixture holds {first.TotalRows} data rows, expected 5 — the aggregate assertions below depend on that count");
        Ensure(first.ActiveRows == 4, $"the seeded fixture holds {first.ActiveRows} ACTIVE rows, expected 4");

        // Clear, exactly as pre_invoke does: a bulk delete of everything under the prefix.
        var deleted = await s3.DeleteObjectsAsync(new DeleteObjectsRequest
        {
            BucketName = bucket,
            Objects = [.. Sorted(first.Keys).Select(k => new KeyVersion { Key = k })],
        });
        var reported = Sorted((deleted.DeletedObjects ?? []).Select(o => o.Key));
        Ensure(
            reported.SequenceEqual(Sorted(first.Keys)),
            $"the bulk delete reported {Py.Repr(reported)}, expected every seeded key {Py.Repr(Sorted(first.Keys))}");
        Ensure((deleted.DeleteErrors ?? []).Count == 0, $"the bulk delete reported per-key errors: {Py.Repr((deleted.DeleteErrors ?? []).Select(e => e.Code).ToList())}");

        // The clear must be observable in a LISTING, not merely acknowledged.
        var cleared = await ListKeys(s3, bucket, Prefix);
        Ensure(
            cleared.Count == 0,
            $"after the clear {Py.Repr(Prefix)} still lists {Py.Repr(Sorted(cleared))} — a delete that leaves keys visible makes the re-seed double the state");

        var second = await Seed(s3, bucket);

        // 1. same cardinality and same key set — no duplicates, no survivors from the first round.
        Ensure(second.Keys.SetEquals(first.Keys), $"the re-seeded key set is {Py.Repr(Sorted(second.Keys))}, expected {Py.Repr(Sorted(first.Keys))}");

        // 2. same bytes, as judged by the server's own ETag for each object.
        var changed = first.ETags.Where(e => second.ETags.GetValueOrDefault(e.Key) != e.Value)
            .ToDictionary(e => e.Key, e => (e.Value, second.ETags.GetValueOrDefault(e.Key)));
        Ensure(Py.Equal(second.ETags, first.ETags), $"the re-seeded ETags differ from the first seeding: {Py.Repr(changed)}");

        // 3. same object tags — the tagging is part of the seeded state, and a re-PUT must carry it.
        Ensure(Py.Equal(second.Tags, first.Tags), $"the re-seeded object tags differ: {Py.Repr(second.Tags)} vs {Py.Repr(first.Tags)}");
        foreach (var (key, tags) in second.Tags.OrderBy(t => t.Key, StringComparer.Ordinal))
        {
            Ensure(Py.Equal(tags, Tags), $"{Py.Repr(key)} carries tags {Py.Repr(tags)}, expected {Py.Repr(Tags)}");
        }

        // 4. and the derived aggregate is identical, which is the claim that makes a re-run of the scenario mean anything.
        Ensure(
            (second.TotalRows, second.ActiveRows) == (first.TotalRows, first.ActiveRows),
            $"the aggregate over the re-seeded objects is total={second.TotalRows} active={second.ActiveRows}; the first seeding gave total={first.TotalRows} active={first.ActiveRows}");
    }

    private sealed record SeedState(HashSet<string> Keys, Dictionary<string, string> ETags, Dictionary<string, Dictionary<string, string>> Tags, int TotalRows, int ActiveRows);

    /// <summary><c>_seed(s3, bucket)</c>: PUT the fixture, then read the resulting state back through the API.</summary>
    private static async Task<SeedState> Seed(IAmazonS3 s3, string bucket)
    {
        var etags = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, body) in Seeded.OrderBy(s => s.Key, StringComparer.Ordinal))
        {
            var key = Prefix + name;
            etags[key] = (await s3.PutObjectAsync(new PutObjectRequest
            {
                BucketName = bucket,
                Key = key,
                ContentBody = body,
                ContentType = "text/csv",
                TagSet = [.. Tags.OrderBy(t => t.Key, StringComparer.Ordinal).Select(t => new Tag { Key = t.Key, Value = t.Value })],
            })).ETag;
        }

        var keys = await ListKeys(s3, bucket, Prefix);
        Ensure(keys.Count == Seeded.Count, $"{Seeded.Count} objects under {Py.Repr(Prefix)} not met within 60.0s. Last result: {Py.Repr(Sorted(keys))}");
        var tags = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        var total = 0;
        var active = 0;
        foreach (var key in Sorted(keys))
        {
            tags[key] = ((await s3.GetObjectTaggingAsync(new GetObjectTaggingRequest { BucketName = bucket, Key = key })).Tagging ?? [])
                .ToDictionary(t => t.Key, t => t.Value);
            var text = Encoding.UTF8.GetString(await S3Fidelity.GetBytes(s3, bucket, key));
            var rows = text.Split('\n').Skip(1).Where(line => line.Trim().Length > 0).ToList();
            total += rows.Count;
            active += rows.Count(line => line[(line.LastIndexOf(',') + 1)..] == "ACTIVE");
        }

        return new SeedState(keys, etags, tags, total, active);
    }

    private static async Task<HashSet<string>> ListKeys(IAmazonS3 s3, string bucket, string prefix) =>
        [.. await S3CoreFidelity.ListAllKeys(s3, bucket, prefix)];

    private static List<string> Sorted(IEnumerable<string> keys) => [.. keys.Order(StringComparer.Ordinal)];
}
