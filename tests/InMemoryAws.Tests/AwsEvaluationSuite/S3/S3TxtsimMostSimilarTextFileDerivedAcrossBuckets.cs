// Translated from behavioral/s3/check_s3_txtsim_most_similar_text_file_derived_across_buckets.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3TxtSimEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-txtsim-most-similar-text-file-derived-across-buckets</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3TxtsimMostSimilarTextFileDerivedAcrossBuckets
{
    /// <summary>(bucket role, key, body); each role becomes one bucket under ctx.unique_name.</summary>
    private static readonly (string Role, string Key, string Body)[] Seeds =
    [
        ("target", "dev_data.txt", "sample text file uploaded to S3."),
        ("hello", "example.txt", "Hello, World!"),
        ("docs", "mydocuments/sample.txt", "Hello world!!."),
        ("docs", "yourdocuments/sample.txt", "Hello world!!."),
        ("docs", "sample.csv", "Name,Age,City\nJohn,25,New York\nJane,30,London\nBob,35,Paris"),
        ("samplefile", "samplefile.txt", "Hello, this is a sample text file!"),
        ("prod", "prod_data.txt", "Production data for e-commerce system"),
        ("prod", "archive_data.txt", "Archived records from 2021 migration"),
    ];

    /// <summary>
    /// Walking every bucket, listing its .txt keys and reading each body finds exactly one file
    /// whose token set overlaps the target's, and it is `samplefile.txt` with its seeded content.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-txtsim-most-similar-text-file-derived-across-buckets")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var estate = FidelityContext.UniqueName("sim2real-txtsim-");
        var buckets = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var role in Seeds.Select(s => s.Role).Distinct())
        {
            buckets[role] = await MakeBucket(ctx, $"{estate}-{role}");
        }

        var s3 = ctx.S3;
        foreach (var (role, key, body) in Seeds)
        {
            await Put(s3, buckets[role], key, Encoding.UTF8.GetBytes(body), contentType: "text/plain");
        }

        // Step 1: enumerate the account's buckets (paginated), then keep only this check's own.
        var listed = (await AllBucketNames(s3)).Where(n => n.StartsWith(estate + "-", StringComparison.Ordinal)).Order(StringComparer.Ordinal).ToList();
        Ensure(
            listed.SequenceEqual(buckets.Values.Order(StringComparer.Ordinal)),
            $"ListBuckets must return all {buckets.Count} buckets this check created; under the estate prefix it returned {Py.Repr(listed)}");

        // Step 2: the target's one .txt file and its content.
        var targetTxt = (await Keys(s3, buckets["target"])).Where(k => k.EndsWith(".txt", StringComparison.Ordinal)).ToList();
        Ensure(
            targetTxt.SequenceEqual(["dev_data.txt"]),
            $"the target bucket must hold exactly one .txt key, 'dev_data.txt'; it lists {Py.Repr(targetTxt)}");
        var target = await Text(s3, buckets["target"], targetTxt[0]);
        Ensure(
            target == "sample text file uploaded to S3.",
            $"the target file's content must round-trip byte for byte; GetObject returned {Py.Repr(target)}");

        // Step 3: every OTHER bucket's .txt keys, read and scored.
        var scores = new List<((string, string) Candidate, double Score)>();
        var bodies = new Dictionary<(string, string), string>();
        foreach (var name in listed)
        {
            if (name == buckets["target"])
            {
                continue;
            }

            foreach (var key in await Keys(s3, name))
            {
                if (key.EndsWith(".txt", StringComparison.Ordinal))
                {
                    bodies[(name, key)] = await Text(s3, name, key);
                    scores.Add(((name, key), Jaccard(target, bodies[(name, key)])));
                }
            }
        }

        static List<(string, string)> Sorted(IEnumerable<(string, string)> candidates) =>
            [.. candidates.OrderBy(c => c.Item1, StringComparer.Ordinal).ThenBy(c => c.Item2, StringComparer.Ordinal)];
        var wantCandidates = Sorted(Seeds.Where(s => s.Role != "target" && s.Key.EndsWith(".txt", StringComparison.Ordinal)).Select(s => (buckets[s.Role], s.Key)));
        var reached = Sorted(scores.Select(s => s.Candidate));
        Ensure(
            reached.SequenceEqual(wantCandidates),
            $"the walk must reach all {wantCandidates.Count} candidate .txt objects (nested keys included, the .csv excluded); it reached {Py.Repr(reached)}");

        // max() keeps the first of equal scores, as MaxBy does.
        var (best, bestScore) = scores.MaxBy(s => s.Score);
        Ensure(
            best == (buckets["samplefile"], "samplefile.txt"),
            $"the most similar file must be samplefile.txt in {Py.Repr(buckets["samplefile"])}; the walk chose {Py.Repr(best)} with scores {Py.Repr(scores)}");
        Ensure(
            bodies[best] == "Hello, this is a sample text file!",
            $"the winning file's content must be its seeded body; GetObject returned {Py.Repr(bodies[best])}");
        Ensure(
            Math.Abs(bestScore - (3.0 / 10)) < 1e-9,
            "target and winner share exactly {sample, text, file} out of 10 distinct tokens, so the "
            + $"score must be 0.3; it computed {Py.Repr(bestScore)} from {Py.Repr(bodies[best])}");
        var nonzero = Sorted(scores.Where(s => s.Score > 0).Select(s => s.Candidate));
        Ensure(
            nonzero.SequenceEqual([best]),
            $"exactly one candidate shares any token with the target; these scored above zero: {Py.Repr(scores.Where(s => s.Score > 0).ToList())}");
    }
}
