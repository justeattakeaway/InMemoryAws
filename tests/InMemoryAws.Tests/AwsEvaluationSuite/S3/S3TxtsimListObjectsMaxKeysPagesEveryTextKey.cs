// Translated from behavioral/s3/check_s3_txtsim_list_objects_max_keys_pages_every_text_key.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3TxtSimEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-txtsim-list-objects-max-keys-pages-every-text-key</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3TxtsimListObjectsMaxKeysPagesEveryTextKey
{
    private static readonly (string Key, string Body)[] Seeds =
    [
        ("archive_data.txt", "Archived records from 2021 migration"),
        ("prod_data.txt", "Production data for e-commerce system"),
        ("samplefile.txt", "Hello, this is a sample text file!"),
    ];

    /// <summary>
    /// ListObjectsV2 with MaxKeys=1 yields one text key per page in order, truncated on every page
    /// but the last, and GetObject on each key the walk discovers returns its seeded body byte-exact —
    /// the retrieval a page-by-page key walk performs as it goes, not just the key names it collects.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-txtsim-list-objects-max-keys-pages-every-text-key")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var name = await MakeBucket(ctx, FidelityContext.UniqueName("sim2real-txtsim-") + "-prod");
        var s3 = ctx.S3;
        foreach (var (key, body) in Seeds)
        {
            await Put(s3, name, key, Encoding.UTF8.GetBytes(body));
        }

        var pages = new List<List<string>>();
        var flags = new List<(bool?, int?, bool)>();
        var bodies = new Dictionary<string, string>(StringComparer.Ordinal);
        string? token = null;
        for (var i = 0; i < Seeds.Length + 2; i++) // bounded: a token on the last page must not spin forever
        {
            var resp = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = name, MaxKeys = 1, ContinuationToken = token });
            var pageKeys = (resp.S3Objects ?? []).Select(o => o.Key).ToList();
            pages.Add(pageKeys);
            flags.Add((resp.IsTruncated, resp.KeyCount, !string.IsNullOrEmpty(resp.NextContinuationToken)));
            foreach (var key in pageKeys)
            {
                bodies[key] = await Text(s3, name, key);
            }

            token = resp.NextContinuationToken;
            if (string.IsNullOrEmpty(token))
            {
                break;
            }
        }

        var want = Seeds.Select(s => s.Key).Order(StringComparer.Ordinal).Select(k => new List<string> { k }).ToList();
        Ensure(
            Py.Equal(pages, want),
            $"MaxKeys=1 must yield one key per page in order {Py.Repr(Seeds.Select(s => s.Key).Order(StringComparer.Ordinal).ToList())}; pages were {Py.Repr(pages)}");
        Ensure(
            flags.SequenceEqual([(true, 1, true), (true, 1, true), (false, 1, false)]),
            $"(IsTruncated, KeyCount, has NextContinuationToken) per page must be truncated twice and final once; observed {Py.Repr(flags)}");
        Ensure(
            Py.Equal(bodies, Seeds.ToDictionary(s => s.Key, s => s.Body, StringComparer.Ordinal)),
            $"GetObject on every key the walk discovers must return its seeded body byte-exact; got {Py.Repr(bodies)}");
    }
}
