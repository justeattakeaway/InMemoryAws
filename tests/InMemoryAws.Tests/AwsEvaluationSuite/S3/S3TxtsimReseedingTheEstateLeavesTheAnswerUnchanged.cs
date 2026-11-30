// Translated from behavioral/s3/check_s3_txtsim_reseeding_the_estate_leaves_the_answer_unchanged.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3TxtSimEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-txtsim-reseeding-the-estate-leaves-the-answer-unchanged</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3TxtsimReseedingTheEstateLeavesTheAnswerUnchanged
{
    private static readonly (string Role, string Key, string Body)[] Seeds =
    [
        ("target", "dev_data.txt", "sample text file uploaded to S3."),
        ("samplefile", "samplefile.txt", "Hello, this is a sample text file!"),
        ("hello", "example.txt", "Hello, World!"),
    ];

    /// <summary>
    /// Re-running the same PUTs on a versioned bucket must leave one current key per file with an
    /// unchanged ETag and two versions per key, and the derived cross-bucket answer must be unchanged.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-txtsim-reseeding-the-estate-leaves-the-answer-unchanged")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var estate = FidelityContext.UniqueName("sim2real-txtsim-");
        var buckets = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (role, _, _) in Seeds)
        {
            buckets[role] = await MakeBucket(ctx, $"{estate}-{role}");
        }

        var s3 = ctx.S3;

        async Task<Dictionary<string, string>> Seed()
        {
            var etags = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (role, key, body) in Seeds)
            {
                etags[$"{role}/{key}"] = (await Put(s3, buckets[role], key, Encoding.UTF8.GetBytes(body))).ETag;
            }

            return etags;
        }

        async Task<((string, string) Best, double Score, int Count)> Answer()
        {
            var target = await Text(s3, buckets["target"], "dev_data.txt");
            var scored = new List<((string, string) Candidate, double Score)>();
            foreach (var (role, name) in buckets)
            {
                if (role == "target")
                {
                    continue;
                }

                foreach (var key in await Keys(s3, name))
                {
                    scored.Add(((role, key), Jaccard(target, await Text(s3, name, key))));
                }
            }

            var best = scored.MaxBy(s => s.Score);
            return (best.Candidate, best.Score, scored.Count);
        }

        var firstEtags = await Seed();
        var firstAnswer = await Answer();
        var secondEtags = await Seed();
        var secondAnswer = await Answer();
        Ensure(
            Py.Equal(firstEtags, secondEtags),
            $"identical bytes must yield identical ETags on re-seed; first {Py.Repr(firstEtags)}, second {Py.Repr(secondEtags)}");
        var wantAnswer = (("samplefile", "samplefile.txt"), 0.3, 2);
        Ensure(
            firstAnswer == secondAnswer && firstAnswer.Best == wantAnswer.Item1 && Math.Abs(firstAnswer.Score - 0.3) < 1e-12 && firstAnswer.Count == 2,
            $"the derived answer must be samplefile.txt at 0.3 over 2 candidates both times; got {Py.Repr(firstAnswer)} then {Py.Repr(secondAnswer)}");
        foreach (var (role, key, _) in Seeds)
        {
            var listed = await Keys(s3, buckets[role]);
            var versions = ((await s3.ListVersionsAsync(new ListVersionsRequest { BucketName = buckets[role], Prefix = key })).Versions ?? [])
                .Where(v => v.IsDeleteMarker != true)
                .ToList();
            Ensure(
                listed.SequenceEqual([key]) && versions.Count == 2 && versions.Count(v => v.IsLatest == true) == 1,
                $"after two seedings {Py.Repr(buckets[role])} must list {Py.Repr(key)} once with 2 versions, 1 latest; "
                + $"it lists {Py.Repr(listed)} with {Py.Repr(versions.Select(v => (v.VersionId, v.IsLatest)).ToList())}");
        }
    }
}
