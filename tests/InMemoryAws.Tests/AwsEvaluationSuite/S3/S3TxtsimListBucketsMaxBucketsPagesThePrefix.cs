// Translated from behavioral/s3/check_s3_txtsim_list_buckets_max_buckets_pages_the_prefix.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3TxtSimEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-txtsim-list-buckets-max-buckets-pages-the-prefix</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3TxtsimListBucketsMaxBucketsPagesThePrefix
{
    /// <summary>
    /// ListBuckets with MaxBuckets=1 over a three-bucket prefix returns one bucket per page in name
    /// order with a ContinuationToken on every page but the last, and GetObject against each bucket
    /// the walk discovered rounds its seeded text back byte for byte.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-txtsim-list-buckets-max-buckets-pages-the-prefix")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var estate = FidelityContext.UniqueName("sim2real-txtsim-");
        var names = new List<string>();
        foreach (var suffix in new[] { "a", "b", "c" })
        {
            names.Add(await MakeBucket(ctx, $"{estate}-{suffix}", harden: false));
        }

        names.Sort(StringComparer.Ordinal);
        var s3 = ctx.S3;
        var bodies = names.ToDictionary(n => n, n => $"text contents for {n}", StringComparer.Ordinal);
        foreach (var name in names)
        {
            await Put(s3, name, "dev_data.txt", Encoding.UTF8.GetBytes(bodies[name]), contentType: "text/plain");
        }

        var pages = new List<List<string>>();
        var tokens = new List<bool>();
        string? token = null;
        for (var i = 0; i < names.Count + 2; i++) // bounded: a token on the last page must not spin forever
        {
            var resp = await s3.ListBucketsAsync(new ListBucketsRequest { Prefix = estate, MaxBuckets = 1, ContinuationToken = token });
            pages.Add([.. (resp.Buckets ?? []).Select(b => b.BucketName)]);
            token = resp.ContinuationToken;
            tokens.Add(!string.IsNullOrEmpty(token));
            if (string.IsNullOrEmpty(token))
            {
                break;
            }
        }

        var want = names.Select(n => new List<string> { n }).ToList();
        Ensure(
            Py.Equal(pages, want),
            $"MaxBuckets=1 must yield one bucket per page in name order, {Py.Repr(want)}; the pages were {Py.Repr(pages)}");
        Ensure(
            tokens.SequenceEqual([true, true, false]),
            $"every page but the last must carry a ContinuationToken; token presence per page was {Py.Repr(tokens)}");

        var readBack = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var n in pages.SelectMany(p => p))
        {
            readBack[n] = await Text(s3, n, "dev_data.txt");
        }

        Ensure(
            Py.Equal(readBack, bodies),
            "GetObject on every bucket the paged walk discovered must round-trip its seeded text byte "
            + $"for byte; the walk's buckets read back {Py.Repr(readBack)}, expected {Py.Repr(bodies)}");
    }
}
