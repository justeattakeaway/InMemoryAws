// Translated from behavioral/s3/check_s3_website_hosting_derivation_selects_exactly_the_website_configured_buckets.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3Fidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-website-hosting-derivation-selects-exactly-the-website-configured-buckets</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3WebsiteHostingDerivationSelectsExactlyTheWebsiteConfiguredBuckets
{
    private const string Check = "s3-website-hosting-derivation-selects-exactly-the-website-configured-buckets";

    /// <summary>
    /// Listing buckets then probing GetBucketWebsite selects exactly the buckets hosting a website.
    ///
    /// The set covers an index site, a redirect-all site, a never-configured and a deleted website.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-website-hosting-derivation-selects-exactly-the-website-configured-buckets")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var @base = FidelityContext.UniqueName("sim2real-scn-webd-");
        var names = new Dictionary<string, string>();
        foreach (var role in new[] { "index", "redirect", "plain", "deleted" })
        {
            var name = $"{@base}-{role}";
            names[role] = name;
            await CreateNamedBucket(ctx, name);
            await TagBucket(s3, name, Check);
            ctx.OnCleanup(() => EmptyAndDelete(s3, name));
        }

        await PutWebsite(s3, names["index"], IndexOnlyWebsite());
        await PutWebsite(s3, names["redirect"], Dict(("RedirectAllRequestsTo", Dict(("HostName", "example.com")))));
        await PutWebsite(s3, names["deleted"], IndexOnlyWebsite());
        await s3.DeleteBucketWebsiteAsync(new DeleteBucketWebsiteRequest { BucketName = names["deleted"] });

        var candidates = await PollUntil(
            async () => (await S3CoreFidelity.ListBucketNames(s3, @base + "-")).Order(StringComparer.Ordinal).ToList(),
            got => got.Count >= 4,
            TimeSpan.FromSeconds(60),
            TimeSpan.FromSeconds(2),
            last => $"ListBuckets shows all four candidate buckets not met within 60.0s. Last result: {Py.Repr(last)}");
        var all = names.Values.Order(StringComparer.Ordinal).ToList();
        Ensure(
            candidates.SequenceEqual(all),
            $"ListBuckets narrowed to {Py.Repr(@base + "-")} must enumerate exactly the four buckets; got {Py.Repr(candidates)}");
        var hosting = await DeriveWebsiteBuckets(ctx, candidates);
        var expected = new[] { names["index"], names["redirect"] }.Order(StringComparer.Ordinal).ToList();
        Ensure(
            hosting.SequenceEqual(expected),
            $"exactly the index website and the redirect-all website host a website; the derivation selected {Py.Repr(hosting)} out of {Py.Repr(candidates)}");

        var indexBody = await Website(s3, names["index"]);
        Ensure(
            indexBody.Keys.SequenceEqual(["IndexDocument"]),
            $"the index site's GetBucketWebsite body must carry only IndexDocument; got keys {Py.Repr(indexBody.Keys.Order(StringComparer.Ordinal).ToList())}");
        var redirectBody = await Website(s3, names["redirect"]);
        Ensure(
            redirectBody.Keys.SequenceEqual(["RedirectAllRequestsTo"]),
            $"the redirect-all site's GetBucketWebsite body must carry only RedirectAllRequestsTo; got keys {Py.Repr(redirectBody.Keys.Order(StringComparer.Ordinal).ToList())}");
    }

    /// <summary>
    /// <c>_derive_website_buckets</c>: a bucket hosts a website iff GetBucketWebsite answers with a
    /// document; NoSuchWebsiteConfiguration is the only code that means "not hosting".
    /// </summary>
    private static async Task<List<string>> DeriveWebsiteBuckets(FidelityContext ctx, List<string> candidates)
    {
        var hosting = new List<string>();
        foreach (var bucket in candidates)
        {
            if (await WebsiteOrNone(ctx, bucket) is not null)
            {
                hosting.Add(bucket);
            }
        }

        return hosting.Order(StringComparer.Ordinal).ToList();
    }
}
