// Translated from behavioral/s3/check_s3_website_hosting_list_buckets_pages_through_every_candidate_one_at_a_time.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3Fidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-website-hosting-list-buckets-pages-through-every-candidate-one-at-a-time</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3WebsiteHostingListBucketsPagesThroughEveryCandidateOneAtATime
{
    private const string Check = "s3-website-hosting-list-buckets-pages-through-every-candidate-one-at-a-time";

    /// <summary>
    /// ListBuckets with Prefix and MaxBuckets=1 pages through every candidate once, one per page, in
    /// name order, with no token after the last. The two boundary candidates — reached before any
    /// continuation, and only once the token drops — round back their exact website document.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-website-hosting-list-buckets-pages-through-every-candidate-one-at-a-time")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var @base = FidelityContext.UniqueName("sim2real-scn-webp-");
        var names = new[] { "a", "b", "c", "d" }.Select(suffix => $"{@base}-{suffix}").ToList();
        foreach (var name in names)
        {
            await CreateNamedBucket(ctx, name);
            ctx.OnCleanup(() => EmptyAndDelete(s3, name));
            await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest
            {
                BucketName = name,
                TagSet = [new Tag { Key = "sim2real:managed", Value = "true" }, new Tag { Key = "sim2real:check", Value = Check }],
            });
        }

        var firstDoc = IndexOnlyWebsite();
        var lastDoc = Dict(("RedirectAllRequestsTo", Dict(("HostName", "example.com"))));
        await PutWebsite(s3, names[0], firstDoc);
        await PutWebsite(s3, names[^1], lastDoc);

        await PollUntil(
            () => S3CoreFidelity.ListBucketNames(s3, @base + "-"),
            got => got.Count >= names.Count,
            TimeSpan.FromSeconds(60),
            TimeSpan.FromSeconds(2),
            last => $"ListBuckets shows every candidate bucket not met within 60.0s. Last result: {Py.Repr(last)}");

        var pages = new List<List<string>>();
        var request = new ListBucketsRequest { Prefix = @base + "-", MaxBuckets = 1 };
        while (true)
        {
            var response = await s3.ListBucketsAsync(request);
            pages.Add([.. (response.Buckets ?? []).Select(b => b.BucketName)]);
            var token = response.ContinuationToken;
            if (string.IsNullOrEmpty(token))
            {
                break;
            }

            Ensure(pages.Count <= names.Count + 2, $"pagination did not terminate after {pages.Count} pages: {Py.Repr(pages)}");
            request.ContinuationToken = token;
        }

        var nonempty = pages.Where(p => p.Count > 0).ToList();
        Ensure(nonempty.TrueForAll(p => p.Count == 1), $"MaxBuckets=1 must cap every page at one bucket; pages {Py.Repr(pages)}");
        var walked = pages.SelectMany(p => p).ToList();
        Ensure(
            walked.SequenceEqual(names),
            $"the token walk must visit every candidate exactly once in name order, {Py.Repr(names)}; it visited {Py.Repr(walked)} over pages {Py.Repr(pages)}");
        var websites = new Dictionary<string, object?>();
        foreach (var name in walked)
        {
            websites[name] = await WebsiteOrNone(ctx, name);
        }

        var want = new Dictionary<string, object?> { [names[0]] = firstDoc, [names[1]] = null, [names[2]] = null, [names[^1]] = lastDoc };
        Ensure(
            Py.Equal(websites, want),
            "the first candidate (reached before any continuation) and the last (reached only once the " +
            "token drops) must round-trip the exact document each was given, and the two in between " +
            $"stay unconfigured; the walk derived {Py.Repr(websites)}");
    }
}
